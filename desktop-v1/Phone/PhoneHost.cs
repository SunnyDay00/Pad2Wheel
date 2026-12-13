using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;
using G7Probe;

namespace G7Pro;

internal sealed class PhoneHost(LanAdapter adapter, bool steering, Func<Telemetry> snapshot, Action<RemoteCenter> dashboardCenter, bool dashboard = true)
{
    internal const int Port = 38671;
    private volatile bool raceEnabled;
    internal bool RaceEnabled { get => dashboard && raceEnabled; set => raceEnabled = dashboard && value; }
    internal string Origin => $"https://{adapter.Address}:{Port}";
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    internal string Link => Origin + "/#" + key;
    internal string PairCode { get; } = RandomNumberGenerator.GetInt32(10000000, 100000000).ToString();
    internal string Fingerprint { get; private set; }
    internal PhoneInput Input { get; } = new();
    internal bool Steering => steering;
    internal LanAdapter Adapter => adapter;
    internal bool HasPaired => Volatile.Read(ref pinUsed) != 0;
    internal bool PinAvailable => Volatile.Read(ref pinUsed) == 0 && Volatile.Read(ref attempts) < 5;
    internal bool Connected => Volatile.Read(ref occupied) == 1;
    internal int Ping => Volatile.Read(ref ping);
    private int occupied, attempts, pinUsed, ping = -1;
    private WebApplication app;
    private X509Certificate2 cert;
    private readonly CancellationTokenSource lifetime = new();
    private static readonly byte[] Html = ReadPage();
    private static readonly byte[] Dashboard = System.Text.Encoding.UTF8.GetBytes(
        System.Text.Encoding.UTF8.GetString(Html).Replace("const needsMotion=true;", "const needsMotion=false;"));

    private static byte[] ReadPage()
    {
        using var stream = typeof(PhoneHost).Assembly.GetManifestResourceStream("G7Pro.Phone.html");
        using var page = new MemoryStream();
        stream.CopyTo(page);
        return page.ToArray();
    }

    internal async Task StartAsync()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Pad2Wheel", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(adapter.Address);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, true));
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
        // Windows Schannel needs an accessible key container, not an ephemeral RSA handle.
        // No root install, no PFX file and no PersistKeySet: release it with this host.
        var pfx = generated.Export(X509ContentType.Pfx);
        try { cert = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.DefaultKeySet); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        Fingerprint = cert.GetCertHashString(HashAlgorithmName.SHA256);

        // No ambient appsettings/command line configuration, no extra interfaces, no public discovery.
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.UseSockets(o => o.NoDelay = true);
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.AddServerHeader = false;
            o.Limits.MaxConcurrentConnections = 16;
            o.Limits.MaxConcurrentUpgradedConnections = 8;
            o.Limits.MaxRequestBodySize = 0;
            o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
            o.Listen(adapter.Address, Port, listener =>
            {
                listener.Protocols = HttpProtocols.Http1;
                listener.UseHttps(cert);
            });
        });
        app = builder.Build();
        app.UseWebSockets();
        app.Run(Serve);
        await app.StartAsync(lifetime.Token).ConfigureAwait(false);
    }

    internal async Task StopAsync()
    {
        lifetime.Cancel();
        Input.Interrupt();
        try
        {
            if (app != null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await app.StopAsync(timeout.Token).ConfigureAwait(false); }
                finally { await app.DisposeAsync().ConfigureAwait(false); }
            }
        }
        finally { cert?.Dispose(); lifetime.Dispose(); }
    }

    private async Task Serve(HttpContext context)
    {
        var r = context.Request;
        var response = context.Response;
        if (!adapter.LocalPeer(context.Connection.RemoteIpAddress) || !HttpMethods.IsGet(r.Method) ||
            r.Host.Value != $"{adapter.Address}:{Port}" || r.QueryString.HasValue)
        { response.StatusCode = 403; return; }
        response.Headers.CacheControl = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Content-Security-Policy"] = $"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src wss://{adapter.Address}:{Port}; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        if (r.Path == "/")
        {
            response.ContentType = "text/html; charset=utf-8";
            await response.Body.WriteAsync(steering ? Html : Dashboard, context.RequestAborted);
            return;
        }
        if (r.Path != "/wheel" || !context.WebSockets.IsWebSocketRequest || r.Headers.Origin != Origin)
        { response.StatusCode = 403; return; }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        using var token = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, context.RequestAborted);
        bool owns = false;
        try
        {
            var data = new byte[1024];
            token.CancelAfter(5000);
            var hello = await socket.ReceiveAsync(data.AsMemory(), token.Token);
            if (!hello.EndOfMessage || hello.MessageType != WebSocketMessageType.Text) return;
            string supplied = System.Text.Encoding.UTF8.GetString(data, 0, hello.Count);
            bool byPin = supplied.Length == 8 && Volatile.Read(ref pinUsed) == 0 &&
                Interlocked.Increment(ref attempts) <= 5 && supplied == PairCode;
            if (!(supplied == key || byPin) || Interlocked.CompareExchange(ref occupied, 1, 0) != 0)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "pairing", token.Token);
                return;
            }
            owns = true;
            Interlocked.Exchange(ref pinUsed, 1);
            long pairedAt = Stopwatch.GetTimestamp();
            if (steering) Input.Interrupt();
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { key, steering, dashboard }),
                WebSocketMessageType.Text, true, token.Token);
            RemoteCenter press = null;
            var send = SendDashboard(socket, token.Token, pairedAt, () => Volatile.Read(ref press));
            try
            {
                long lastSeq = 0;
                double lastTime = -1, lastAngle = 0;
                long lastCenter = 0, lastEcho = 0, lastId = 0;
                while (!send.IsCompleted && socket.State == WebSocketState.Open)
                {
                    token.CancelAfter(2000);
                    var msg = await socket.ReceiveAsync(data.AsMemory(), token.Token);
                    long now = Stopwatch.GetTimestamp();
                    if (!msg.EndOfMessage || msg.MessageType != WebSocketMessageType.Text) break;
                    var packet = JsonSerializer.Deserialize<double[]>(data.AsSpan(0, msg.Count));
                    if (packet == null || packet.Length < 2 || !double.IsFinite(packet[0]) || packet[0] < 0 ||
                        packet[0] > 9007199254740991L) break;
                    long echo = (long)packet[0];
                    double ahead = now * (1000.0 / Stopwatch.Frequency) - echo;
                    if (echo < lastEcho || ahead < -1 || ahead >= 250) break;
                    if (echo != lastEcho)
                    {
                        Volatile.Write(ref ping, Math.Max(0, (int)Math.Round(ahead)));
                        lastEcho = echo;
                    }
                    if (packet.Length == 2 && packet[1] == 0) continue;
                    if (packet.Length is 2 or 3 && packet[1] == 1)
                    {
                        if (!dashboard) continue;
                        // Accept the previous page's two-field press. New pages correlate
                        // each result and never replay an unacknowledged request.
                        double raw = packet.Length == 2 ? lastId + 1 : packet[2];
                        if (!double.IsFinite(raw) || raw != Math.Truncate(raw) || raw < 1 || raw > 9007199254740991L) break;
                        if (raw <= lastId) continue;
                        lastId = (long)raw;
                        var next = new RemoteCenter(lastId, now, token.Token);
                        Interlocked.Exchange(ref press, next)?.Cancel();
                        var view = snapshot();
                        if (lastCenter != 0 && Frame.Seconds(now, lastCenter) < .4) next.Cancel("cooldown");
                        else if (!view.Running) next.Cancel("stopped");
                        else if (!view.Fresh || steering && (view.FrameAt < pairedAt || Input.Diagnostic == null)) next.Cancel("input");
                        else
                        {
                            lastCenter = now;
                            dashboardCenter(next);
                        }
                        continue;
                    }
                    if (!steering || packet.Length != 11 || packet[1] != Math.Truncate(packet[1])) break;
                    var frame = new PhoneSample((long)packet[1], packet[2], packet[3],
                        new(packet[4], packet[5], packet[6]), new(packet[7], packet[8], packet[9]), now, packet[10]);
                    if (!double.IsFinite(frame.DispatchMs) || frame.DispatchMs is < -1 or >= 250) break;
                    if (!frame.Valid || frame.Sequence <= lastSeq || frame.Time <= lastTime) break;
                    if (lastSeq > 0)
                    {
                        double dt = frame.Time - lastTime;
                        if (dt >= 250 || Math.Abs(frame.Angle - lastAngle) > 3 + 2.5 * dt) break;
                    }
                    lastSeq = frame.Sequence;
                    lastTime = frame.Time;
                    lastAngle = frame.Angle;
                    Input.Offer(frame);
                }
            }
            finally { token.Cancel(); press?.Cancel(); await send; }
        }
        catch (Exception error) when (error is WebSocketException or OperationCanceledException or JsonException or IOException) { }
        finally
        {
            if (owns)
            {
                if (steering) Input.Interrupt();
                Volatile.Write(ref ping, -1);
                Volatile.Write(ref occupied, 0);
            }
        }
    }

    private async Task SendDashboard(WebSocket socket, CancellationToken token, long pairedAt, Func<RemoteCenter> latestCenter)
    {
        using var feed = new RaceFeed();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        do
        {
            var view = snapshot();
            // The engine snapshot can still belong to the previous socket on the first tick.
            // Never show that angle or enable the button until this connection supplies a frame.
            if (steering && view.Running && view.FrameAt < pairedAt)
                view = new Telemetry("等待当前连接的转向数据", 3, true, CenterHint: "input");
            var center = latestCenter();
            var race = RaceEnabled ? feed.Poll(view, true, Stopwatch.GetTimestamp()) : null;
            if (race == null) feed.Dispose();
            long echo = (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
            var bytes = !dashboard ? JsonSerializer.SerializeToUtf8Bytes(new { echo, running = view.Running }) :
                JsonSerializer.SerializeToUtf8Bytes(new {
                echo,
                centerHint = view.CenterHint, centerId = center?.Id, centerState = center?.State,
                angle = Math.Round(view.Angle, 1), gas = view.Throttle, brake = view.Brake,
                preview = view.Preview.HasValue ? Math.Round(view.Preview.Value, 1) : (double?)null,
                race = race == null ? null : new { state = race.State, kmh = race.Kmh, rpm = race.Rpm, limit = race.Limit, gear = race.Gear },
                hz = Math.Round(view.InputRate), ping = Ping, ready = view.Fresh && view.Stage == 4,
                running = view.Running, live = view.Live, stage = view.Stage, fresh = view.Fresh
            });
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, token);
        } while (await timer.WaitForNextTickAsync(token));
    }
}
