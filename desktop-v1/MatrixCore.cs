using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace G7Pro;

internal sealed class Gyro
{
    public double X,Y,Z,Angle;
    public int Axis=2, Sign=1, Count;
    public long Last=-1, Epoch;
    public bool Ready;
    public string Status="请静止校准";
    uint seq,ms;
    double sum,squares,bias;
    bool calibrating;

    public void Stop(string reason)
    {
        Ready=calibrating=false;
        Last=-1;
        Count=0;
        Angle=sum=squares=0;
        Epoch++;
        Status=reason;
    }
    public void Begin(int axis,bool reverse)
    {
        Stop("保持静止约 2 秒");
        Axis=axis;
        Sign=reverse?-1:1;
        calibrating=true;
    }
    public bool Fresh(long now)
    {
        if(Last>=0 && now-Last>=200) Stop("断流 · 请重新静止校准");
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
        {Stop("序号或时间异常 · 请重新校准");return;}
        Last=now;seq=s;ms=t;
        X=BinaryPrimitives.ReadInt16LittleEndian(data[8..])/64d;
        Y=BinaryPrimitives.ReadInt16LittleEndian(data[10..])/64d;
        Z=BinaryPrimitives.ReadInt16LittleEndian(data[12..])/64d;
        double v=Axis==0?X:Axis==1?Y:Z;
        if(calibrating)
        {
            if(Math.Max(Math.Abs(X),Math.Max(Math.Abs(Y),Math.Abs(Z)))>4)
            {Stop("检测到移动 · 请重新校准");return;}
            sum+=v;squares+=v*v;
            if(++Count==100)
            {
                bias=sum/Count;
                if(squares/Count-bias*bias>.25){Stop("静止不稳 · 请重新校准");return;}
                Ready=true;calibrating=false;Status="校准完成 · 启动后请回中";
            }
        }
        else if(Ready && Math.Abs(v-bias)>.35)
            Angle=Math.Clamp(Angle+Sign*(v-bias)*dt/1000,-90,90);
    }
}

internal static class MatrixFlash
{
    public const string Firmware="4e359aa3ca0754021bfbc6e4827cf1e4c2acb773d75bff2b401bd8dd26602b8e";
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
