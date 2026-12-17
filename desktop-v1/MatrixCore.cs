using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace G7Pro;

// Direction of a positive (right) steering turn, expressed in board coordinates.
internal sealed record SteeringAxis(double X, double Y, double Z)
{
    internal bool Valid => Math.Abs(X*X + Y*Y + Z*Z - 1) < 1e-5;
    internal double Project(Vector3 rotation) => X*rotation.X + Y*rotation.Y + Z*rotation.Z;
    internal static SteeringAxis Fit(Vector3 turn, double travel)
    {
        double degrees = turn.Length();
        if (!double.IsFinite(degrees) || degrees is < 20 or > 110)
            throw new InvalidOperationException("请从正中向右转约 45°，停稳后再转回。");
        // For a rigid, one-way turn, the net vector and the travelled arc
        // have almost equal length. Reject wobble, reversals and short taps.
        if (!double.IsFinite(travel) || travel <= 0 || degrees < travel * .95)
            throw new InvalidOperationException("转动方向变化太大。请固定开发板，只向右转动，先不要回转。");
        return new(turn.X / degrees, turn.Y / degrees, turn.Z / degrees);
    }
}

internal sealed class Gyro
{
    public Vector3 Raw { get; private set; }
    public Vector3 Rates { get; private set; }
    // Keep the three integrated axes separate. Axis and Sign select the panel
    // preview. The saved steering binding selects the actual vJoy input.
    private readonly double[] angles = new double[3];
    public double Angle => Sign * angles[Axis];
    internal double Preview(int axis, bool reverse) => (reverse ? -1 : 1) * angles[axis];
    // Project the integral of the full rate vector, before any per-axis clamping.
    // For a fixed mount this equals integrating dot(rate, steeringAxis) per sample.
    internal Vector3 Rotation { get; private set; }
    internal double Travel { get; private set; }
    internal int ClippedSamples { get; private set; }
    private int stillMs;
    internal bool Still => Ready && stillMs >= 240;
    internal double Mixed(SteeringAxis axis) => Math.Clamp(axis.Project(Rotation), -90, 90);
    internal double[] Snapshot(SteeringAxis axis = null) =>
        axis == null ? [..angles] : [..angles, Mixed(axis)];
    internal void Zero()
    {
        Array.Clear(angles);
        Rotation = Vector3.Zero;
        Travel = 0;
        ClippedSamples = 0;
    }
    internal string Center(long now, bool apply)
    {
        if (apply) Zero();
        return Fresh(now) && Ready ? "ready" : "input";
    }
    public int Axis=2, Sign=1;
    public long Last=-1, Epoch;
    public bool Ready;
    public string Status="等待数据";
    uint seq,ms;
    Vector3 bias,previous;
    static readonly Vector3 deadband=new(.45f);
    bool haveBias;

    public void Stop(string reason)
    {
        Ready=false;
        stillMs=0;
        Last=-1;
        Zero();
        Raw=Rates=previous=Vector3.Zero;
        Epoch++;
        Status=reason;
    }
    public void Begin(int axis,bool reverse)
    {
        Stop("等待数据");
        haveBias=false;
        bias=Vector3.Zero;
        Axis=axis;
        Sign=reverse?-1:1;
    }
    static float Peak(Vector3 v)=>MathF.Max(MathF.Abs(v.X),MathF.Max(MathF.Abs(v.Y),MathF.Abs(v.Z)));
    static float Filter(float rate,float last,float threshold)
    {
        if(MathF.Abs(rate)<=threshold)return 0;
        // Reject a single small spike without delaying a clear steering input.
        if(MathF.Abs(rate)<2 && (MathF.Abs(last)<=threshold || last*rate<=0))return 0;
        return rate;
    }
    public bool Fresh(long now)
    {
        if(Last>=0 && now-Last>=200) Stop("数据中断");
        return Last>=0;
    }
    public void Feed(ReadOnlySpan<byte> data,long now)
    {
        if(data.Length!=14){Stop("数据格式异常");return;}
        Fresh(now);
        uint s=BinaryPrimitives.ReadUInt32LittleEndian(data);
        uint t=BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        uint dt=unchecked(t-ms), ds=unchecked(s-seq);
        if(Last>=0 && (ds is 0 or > 10 || dt is < 10 or >= 200))
        {Stop("序号或时间异常");return;}
        bool first = Last < 0;
        Last=now;seq=s;ms=t;
        Raw=new(BinaryPrimitives.ReadInt16LittleEndian(data[8..])/64f,
                BinaryPrimitives.ReadInt16LittleEndian(data[10..])/64f,
                BinaryPrimitives.ReadInt16LittleEndian(data[12..])/64f);
        // The first valid frame is immediately usable. Never use a button
        // press to learn angular velocity: a moving wheel can be zeroed too.
        if (!haveBias && Peak(Raw)<=12) { bias=Raw; haveBias=true; }
        Ready=true;
        Status="在线";
        if (first) dt=0;
        var r=Raw-bias;
        Rates=new(Filter(r.X,previous.X,deadband.X),Filter(r.Y,previous.Y,deadband.Y),Filter(r.Z,previous.Z,deadband.Z));
        bool quiet = (r/deadband).LengthSquared() <= 1;
        stillMs = quiet ? Math.Min(1000,stillMs+(int)dt) : 0;
        if (Peak(Raw)>=511) ClippedSamples++;
        // Gate the vector as a whole, preserving small components of a tilted turn.
        if (!quiet && (r.LengthSquared()>=4 || Vector3.Dot(previous,r)>0))
        {
            var delta = r * (dt / 1000f);
            Rotation += delta;
            Travel += delta.Length();
        }
        previous=r;
        // Slowly track thermal drift only inside the neutral band. Never recenter a held turn.
        if(quiet)bias+=r*(dt/5000f);
        for(int i=0;i<angles.Length;i++)
            angles[i]=Math.Clamp(angles[i]+Rates[i]*dt/1000d,-90,90);
    }
}

// Both legs describe the same axis in the board's local frame. A right turn
// fixes the sign; the return leg checks that the mount did not slip.
internal sealed class MountCalibration
{
    private readonly long epoch, started;
    private readonly Vector3 origin;
    private readonly double startTravel;
    private readonly int clipped;
    private Vector3 right;
    private double rightTravel;
    internal bool Returning { get; private set; }
    internal double Distance { get; private set; }
    internal SteeringAxis Result { get; private set; }

    internal MountCalibration(Gyro gyro, long now)
    {
        if (gyro.Center(now, false) != "ready")
            throw new InvalidOperationException("请先连接开发板，收到数据后再学习转轴。");
        epoch=gyro.Epoch;
        started=now;
        origin=gyro.Rotation;
        startTravel=gyro.Travel;
        clipped=gyro.ClippedSamples;
    }

    internal void Update(Gyro gyro, long now)
    {
        if (!gyro.Fresh(now) || !gyro.Ready || gyro.Epoch!=epoch || gyro.Travel<startTravel)
            throw new InvalidOperationException("数据中断或基准已变化，请停稳后重新学习。");
        if (gyro.ClippedSamples!=clipped) throw new InvalidOperationException("转动过快，请慢一些重新学习。");
        if (now-started>45000) throw new InvalidOperationException("学习已超时，请回到正中后重试。");
        var motion=gyro.Rotation-origin;
        Distance=motion.Length();
        Result=null;
        if (!gyro.Still) return;
        if (!Returning)
        {
            if (gyro.Travel-startTravel<20) return;
            SteeringAxis.Fit(motion,gyro.Travel-startTravel);
            right=motion;
            rightTravel=gyro.Travel;
            Returning=true;
            return;
        }
        if (Distance>Math.Max(4,right.Length()*.12)) return;
        var back=right-motion;
        SteeringAxis.Fit(back,gyro.Travel-rightTravel);
        if (Vector3.Dot(Vector3.Normalize(right),Vector3.Normalize(back))<.98f)
            throw new InvalidOperationException("往返方向不一致，请检查固定是否牢固，再重新学习。");
        var n=Vector3.Normalize(right+back);
        Result=new(n.X,n.Y,n.Z);
    }
}

internal static class MatrixFlash
{
    public const string Firmware="226def0c528a0c4101cf5283cb380b264e866f87d30662be52aaa3cd55a2fa1c";
    public const string Tool="069db0f1e4d8f929f36d0f60243499eb670626c03a686376728998aaaad2f664";
    public static void Check(Stream stream,string expected)
    {
        if(!Convert.ToHexString(SHA256.HashData(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256 校验失败，请重新解压原包。");
    }
    public static string[] Args(string port,bool write)
    {
        if(!Regex.IsMatch(port??"", @"\ACOM[1-9][0-9]{0,3}\z")) throw new InvalidDataException("请选择实际 COM 端口");
        return ["--chip","esp32s3","--port",port,"--baud","460800","--after",write?"hard_reset":"no_reset",
            ..(write?new[]{"write_flash","0x0","MatrixGyro.bin"}:new[]{"flash_id"})];
    }
    public static bool Matches(string output)=>output.Contains("ESP32-S3") && output.Contains("Detected flash size: 4MB");
}
