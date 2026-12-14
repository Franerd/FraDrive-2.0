using FraDrive.Core;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

public class DirectZipTests
{
    sealed class Remote(long length,string hash):HttpMessageHandler
    {
        public List<string> Methods=new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            string method=request.RequestUri!.AbsolutePath;
            Methods.Add(method);
            var args=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if(method=="/operations/copyfile")
            {
                Assert.True(args.GetProperty("_config").GetProperty("immutable").GetBoolean());
                Assert.Equal("volume:",args.GetProperty("dstFs").GetString());
                Assert.StartsWith("FraDrive-",args.GetProperty("dstRemote").GetString());
            }
            object result=method switch{
                "/operations/copyfile"=>new {jobid=3000000000L},
                "/job/status"=>new {finished=true,success=true,output=new {item=new {Size=length,Hashes=new {md5=hash}}}},
                "/operations/stat"=>new {jobid=3000000001L},
                "/vfs/refresh"=>new {},
                _=>throw new InvalidOperationException()
            };
            return new(HttpStatusCode.OK){Content=JsonContent.Create(result,options:new JsonSerializerOptions())};
        }
    }
    [Theory]
    [InlineData("success")]
    [InlineData("hash")]
    [InlineData("size")]
    [InlineData("invalid")]
    [InlineData("cancel")]
    public async Task Verify(string mode)
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");
        try
        {
            if(mode=="invalid")File.WriteAllText(path,"not an archive");
            else using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))zip.CreateEntry("probe");
            byte[] src=File.ReadAllBytes(path);
            var remote=new Remote(mode=="size"?210_000_000_000L:src.Length,mode=="hash"?"wrong":Convert.ToHexString(MD5.HashData(src)).ToLowerInvariant());
            using var rc=new HttpClient(remote){BaseAddress=new Uri("http://localhost/")};
            Task Send()=>DirectZip.Send(rc,path,DirectZip.Folder(),new Progress<string>(),new CancellationToken(mode=="cancel"));
            if(mode=="success"){await Send();Assert.Contains("/vfs/refresh",remote.Methods);}
            else if(mode=="invalid"){await Assert.ThrowsAsync<InvalidDataException>(Send);Assert.Empty(remote.Methods);}
            else if(mode=="cancel"){await Assert.ThrowsAnyAsync<OperationCanceledException>(Send);Assert.Empty(remote.Methods);}
            else {await Assert.ThrowsAsync<IOException>(Send);Assert.DoesNotContain("/vfs/refresh",remote.Methods);}
            Assert.Equal(src,File.ReadAllBytes(path));
        }
        finally{File.Delete(path);}
    }
}
