using System.IO;
using System.IO.Compression;
using System.Net.Http;

namespace G7Pro;

internal static class MatrixTool
{
    const string Release="https://github.com/espressif/esptool/releases/download/v4.8.1/esptool-v4.8.1-win64.zip";
    const string ArchiveHash="2483d409e241d8826ae0ff023eecf31a7d4de6c10ca5ee855b1420cdfd53aaf6";

    internal static string Locate(string folder)
    {
        var bundled=Path.Combine(folder,"esptool.exe");
        if(File.Exists(bundled))return bundled;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pad2Wheel","Tools","esptool-4.8.1","esptool.exe");
    }

    internal static async Task Download(string destination)
    {
        using var client=new HttpClient {Timeout=TimeSpan.FromMinutes(5),MaxResponseContentBufferSize=40*1024*1024};
        var bytes=await client.GetByteArrayAsync(Release).ConfigureAwait(false);
        Install(bytes,destination);
    }

    internal static void Install(byte[] bytes,string destination)
    {
        using var stream=new MemoryStream(bytes,false);
        MatrixFlash.Check(stream,ArchiveHash);
        stream.Position=0;
        using var zip=new ZipArchive(stream);
        var directory=Directory.CreateDirectory(Path.GetDirectoryName(destination));
        var temp=Path.Combine(directory.FullName,Path.GetRandomFileName());
        try
        {
            zip.GetEntry("esptool-win64/esptool.exe").ExtractToFile(temp);
            using(var file=File.OpenRead(temp))MatrixFlash.Check(file,MatrixFlash.Tool);
            zip.GetEntry("esptool-win64/LICENSE").ExtractToFile(Path.Combine(directory.FullName,"LICENSE"),true);
            File.Move(temp,destination);
        }
        finally { File.Delete(temp); }
    }
}
