using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace G7Pro;

internal static partial class GameConfig
{
    internal sealed record Backup(string File, string Label, string Digest);
    internal sealed record Preview(GameProfile Game, string Path, string Root, byte[] Before, byte[] After,
        int Axes, Backup Restore)
    {
        internal bool Changed => !Before.AsSpan().SequenceEqual(After);
        internal string Difference()
        {
            if (!Changed) return "文件已经是所选状态，无需写入。";
            var a = Utf8.GetString(Before).ReplaceLineEndings("\n").Split('\n');
            var b = Utf8.GetString(After).ReplaceLineEndings("\n").Split('\n');
            var text = new StringBuilder();
            int n = Math.Max(a.Length,b.Length);
            for (int i=0; i<n; ++i)
            {
                var old = a.ElementAtOrDefault(i);
                var next = b.ElementAtOrDefault(i);
                if (old == next) continue;
                text.AppendLine($"行 {i+1}");
                if (old != null) text.AppendLine("− " + old);
                if (next != null) text.AppendLine("+ " + next);
            }
            return text.Length == 0 ? "仅换行格式变化。" : text.ToString();
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static string History(string path, string root) =>
        Path.Combine(root, "game-history", Hash(Utf8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    private static void SafePath(string path)
    {
        if (OperatingSystem.IsWindows() && path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidOperationException("请使用本机上的配置文件。");
        for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("配置或备份目录经过链接，未写入。");
    }

    internal static Backup[] Backups(string path, string root)
    {
        var dir = History(path,root);
        SafePath(dir);
        var list = new List<Backup>();
        if (Directory.Exists(dir))
            foreach (var file in Directory.EnumerateFiles(dir,"*.bak").OrderDescending())
            {
                var parts = Path.GetFileNameWithoutExtension(file).Split('_');
                if (parts.Length != 3 || parts[2].Length != 64 ||
                    !DateTime.TryParseExact(parts[0],"yyyyMMddHHmmssfffffff",System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var when)) continue;
                list.Add(new(file,$"{when:yyyy-MM-dd HH:mm:ss}  ·  操作前  {parts[2][..8]}",parts[2]));
            }
        if (HasBackup(path)) list.Add(new(path+BackupSuffix,"旧版首次备份 · 无历史摘要",null));
        return list.ToArray();
    }

    // Axes mask: 1 = X, 2 = Y, 4 = Z. Zero is the explicitly requested legacy template.
    internal static Preview Prepare(GameProfile game, string path, string root, int axes, Backup restore = null)
    {
        path = Path.GetFullPath(path);
        SafePath(Path.GetDirectoryName(path));
        if (!Path.GetFileName(path).Equals(FileName(game), StringComparison.OrdinalIgnoreCase) || axes is <0 or >7)
            throw new InvalidOperationException("配置文件名或轴无效。");
        var before = ReadFile(path);
        byte[] after;
        if (restore != null)
        {
            if (!Backups(path,root).Contains(restore)) throw new InvalidOperationException("备份不属于所选配置。");
            after = ReadFile(restore.File);
            if (restore.Digest != null && Hash(after) != restore.Digest)
                throw new InvalidOperationException("备份内容已变更，停止还原。");
            if (game.Id == "fh4")
            {
                if (Slot(Utf8.GetString(before).TrimStart('\uFEFF')).Attribute("Id")?.Value !=
                    Slot(Utf8.GetString(after).TrimStart('\uFEFF')).Attribute("Id")?.Value)
                    throw new InvalidOperationException("存档槽位已改变，停止还原。");
            }
            else
            {
                ValidateTruck(Utf8.GetString(before).TrimStart('\uFEFF'));
                ValidateTruck(Utf8.GetString(after).TrimStart('\uFEFF'));
            }
        }
        else
        {
            if (game.Id == "fh4" && axes == 0 && (string)Slot(Utf8.GetString(before).TrimStart('\uFEFF')).Attribute("PrimaryDeviceVidPid")
                != (string)XElement.Parse(Asset("ForzaWheel.xml")).Attribute("PrimaryDeviceVidPid"))
                throw new InvalidOperationException("不会用整套模板覆盖其他方向盘。请先在游戏内为 vJoy 建立自定义方向盘 1。");
            after = Rewrite(game,before,axes);
        }
        if (after.Length > MaxBytes) throw new InvalidOperationException("结果过大。");
        return new(game,path,root,before,after,axes,restore);
    }

    // Require identical bytes to the preview even if Steam or another editor wrote after review.
    internal static bool Commit(Preview plan, Func<string,bool> running = null)
    {
        running ??= Running;
        using var mutex = new Mutex(false, @"Local\OpenBot.G7Pro.GameConfiguration");
        try { if (!mutex.WaitOne(0)) throw new InvalidOperationException("另一项游戏配置操作正在进行。"); }
        catch (AbandonedMutexException) { }
        try
        {
            void Check()
            {
                if (running(plan.Game.Process)) throw new InvalidOperationException("请完全退出游戏。");
                SafePath(Path.GetDirectoryName(plan.Path));
                if (!ReadFile(plan.Path).AsSpan().SequenceEqual(plan.Before))
                    throw new InvalidOperationException("配置在预览后发生变化，请重新核对。");
            }
            Check();
            if (!plan.Changed) return false;
            var dir = History(plan.Path,plan.Root);
            SafePath(dir);
            Directory.CreateDirectory(dir);
            SafePath(dir);
            var backup = Path.Combine(dir,$"{DateTime.UtcNow:yyyyMMddHHmmssfffffff}_{Guid.NewGuid():N}_{Hash(plan.Before)}.bak");
            KeepBackup(backup, plan.Before);
            if (!ReadFile(backup).AsSpan().SequenceEqual(plan.Before)) throw new IOException("备份复核失败。");
            var pending = Path.Combine(Path.GetDirectoryName(plan.Path),".p2w-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                WriteNew(pending, plan.After);
                Check();
                File.Replace(pending,plan.Path,null);
                if (!ReadFile(plan.Path).AsSpan().SequenceEqual(plan.After))
                    throw new InvalidOperationException("写入后文件变化，已保留操作前备份。请检查同步。");
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
            return true;
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static XElement Slot(string source)
    {
        var matches = XDocument.Parse(source).Descendants("RawGameControllerInputMappingProfile")
            .Where(e => (string)e.Attribute("UserFacingName") == "IDS_CustomWheelProfile_1").ToArray();
        var match = WheelBlock.Matches(source);
        if (matches.Length != 1 || match.Count != 1 || !Guid.TryParse((string)matches[0].Attribute("Id"),out _) ||
            !XNode.DeepEquals(matches[0],XElement.Parse(match[0].Value)))
            throw new InvalidOperationException("未找到唯一可识别的自定义方向盘配置 1。");
        return matches[0];
    }
    private static void ValidateTruck(string source)
    {
        var devices = SiiLine.Matches(source).Where(m => m.Groups["key"].Value == "device joy").ToArray();
        if (!source.StartsWith("SiiNunit", StringComparison.Ordinal) || devices.Length != 1 ||
            !devices[0].Groups["value"].Value.Contains("|{BEAD1234-",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请先在欧卡 2 选择键盘 + vJoy，并退出游戏。");
    }
    private static string PatchForza(string source, int axes)
    {
        var slot = Slot(source);
        var template = XElement.Parse(Asset("ForzaWheel.xml"));
        if ((string)slot.Attribute("PrimaryDeviceVidPid") != (string)template.Attribute("PrimaryDeviceVidPid"))
            throw new InvalidOperationException("请先在游戏内为 vJoy 建立自定义方向盘 1；不能覆盖其他实体方向盘。");
        var match = WheelBlock.Match(source);
        var target = XElement.Parse(match.Value, LoadOptions.PreserveWhitespace);
        XElement Context(XElement item) => item.Elements("Context").Single(e => (string)e.Attribute("Context") == "0");
        var context = Context(target);
        foreach (var (bit,key) in new[] { (1,"2"),(2,"0"),(4,"1") })
        {
            if ((axes & bit) == 0) continue;
            var values = context.Elements("Value").Where(v => (string)v.Attribute("Key") == key).ToArray();
            var replacement = Context(template).Elements("Value").Single(v => (string)v.Attribute("Key") == key && v.HasElements);
            if (values.Length is <1 or >2 || values.Count(v => v.HasElements)>1 ||
                values.Any(v => v.Elements().Any(e => e.Name != "InputCmdLow" || (string)e.Attribute("InputType") != "Axis" ||
                    (string)e.Attribute("VidPid") != (string)template.Attribute("PrimaryDeviceVidPid")) || v.Elements().Count()>1))
                throw new InvalidOperationException("轴已有其他设备或复合绑定，请在游戏内核对。");
            var chosen = values.FirstOrDefault(v => v.HasElements) ?? values.Last();
            if (!XNode.DeepEquals(chosen.Elements().SingleOrDefault(),replacement.Elements().Single()))
            {
                if (chosen.HasElements) chosen.Elements().Single().ReplaceWith(new XElement(replacement.Elements().Single()));
                else chosen.Add(new XElement(replacement.Elements().Single()));
            }
        }
        if (XNode.DeepEquals(slot,XElement.Parse(target.ToString(SaveOptions.DisableFormatting)))) return source;
        var block = target.ToString(SaveOptions.DisableFormatting).ReplaceLineEndings(source.Contains("\r\n") ? "\r\n" : "\n");
        var result = source[..match.Index]+block+source[(match.Index+match.Length)..];
        _ = Slot(result);
        return result;
    }
}
