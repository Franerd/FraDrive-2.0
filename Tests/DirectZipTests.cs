using FraDrive.Core;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

public class DirectZipTests
{
    sealed class Remote(long length,string hash,string mode,CancellationTokenSource cancel):HttpMessageHandler
    {
        public List<string> Methods=new();
        public string Temporary="",Final="";
        int stats;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var method=request.RequestUri!.AbsolutePath;
            Methods.Add(method);
            var args=await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            object result;
            switch(method)
            {
                case "/operations/about":
                    result=new {free=mode=="unknown"?-1L:mode=="low"?length-1:length};break;
                case "/operations/copyfile":
                    Assert.True(args.GetProperty("_config").GetProperty("immutable").GetBoolean());
                    Temporary=args.GetProperty("dstRemote").GetString()!;
                    Assert.Contains(".fradrive-incomplete-",Temporary);
                    Assert.Equal("volume:",args.GetProperty("dstFs").GetString());
                    if(mode=="cancel-upload")cancel.Cancel();
                    result=new {jobid=3000000000L};break;
                case "/job/stop":result=new {};break;
                case "/job/status":
                    var job=args.GetProperty("jobid").GetInt64();
                    result=new {finished=true,success=!(mode=="upload-fail" && job==3000000000L) &&
                        !(mode=="move-fail" && job==3000000002L),
                        output=new {item=new {Size=length,Hashes=new {md5=hash}}}};break;
                case "/operations/stat":
                    stats++;
                    if(stats==1){
                        Assert.Equal(Temporary,args.GetProperty("remote").GetString());
                        if(mode=="cancel-check")cancel.Cancel();
                        result=new {jobid=3000000001L};
                    }else if(stats==2){
                        Final=args.GetProperty("remote").GetString()!;
                        Assert.DoesNotContain(".fradrive-incomplete-",Final);
                        result=new {item=mode=="occupied"?(object)new {Size=1}:null};
                    }else{
                        Assert.Equal(Final,args.GetProperty("remote").GetString());
                        result=new {item=new {Size=length,Hashes=new {md5=mode=="final-hash"?"wrong":hash}}};
                    }
                    break;
                case "/operations/movefile":
                    Assert.Equal(Temporary,args.GetProperty("srcRemote").GetString());
                    Assert.Equal(Final,args.GetProperty("dstRemote").GetString());
                    Assert.True(args.GetProperty("_config").GetProperty("immutable").GetBoolean());
                    if(mode=="cancel-promote")cancel.Cancel();
                    result=new {jobid=3000000002L};break;
                case "/vfs/refresh":result=new {};break;
                default:throw new InvalidOperationException(method);
            }
            return new(HttpStatusCode.OK){Content=JsonContent.Create(result,options:new JsonSerializerOptions())};
        }
    }
    [Theory]
    [InlineData("low")][InlineData("unknown")][InlineData("success")]
    [InlineData("hash")][InlineData("size")][InlineData("invalid")]
    [InlineData("cancel")][InlineData("cancel-upload")][InlineData("cancel-check")]
    [InlineData("upload-fail")][InlineData("occupied")][InlineData("move-fail")]
    [InlineData("final-hash")][InlineData("cancel-promote")]
    public async Task Verify(string mode)
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");
        try
        {
            if(mode=="invalid")File.WriteAllText(path,"not an archive");
            else using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))zip.CreateEntry("probe");
            byte[] src=File.ReadAllBytes(path);
            using var cancel=new CancellationTokenSource();
            if(mode=="cancel")cancel.Cancel();
            var remote=new Remote(mode=="size"?210_000_000_000L:src.Length,
                mode=="hash"?"wrong":Convert.ToHexString(MD5.HashData(src)),mode,cancel);
            using var rc=new HttpClient(remote){BaseAddress=new Uri("http://localhost/")};
            Task Send()=>DirectZip.Send(rc,path,DirectZip.Folder(),new Progress<string>(),cancel.Token);
            if(mode is "success" or "cancel-promote"){
                await Send();
                Assert.Contains("/vfs/refresh",remote.Methods);
                Assert.Equal(1,remote.Methods.Count(m=>m=="/operations/movefile"));
            }else if(mode=="low")await Assert.ThrowsAsync<InsufficientCloudSpaceException>(Send);
            else if(mode=="unknown")await Assert.ThrowsAsync<UnknownCloudSpaceException>(Send);
            else if(mode=="invalid")await Assert.ThrowsAsync<InvalidDataException>(Send);
            else if(mode.StartsWith("cancel"))await Assert.ThrowsAnyAsync<OperationCanceledException>(Send);
            else await Assert.ThrowsAsync<IOException>(Send);
            if(mode is "hash" or "size" or "cancel-upload" or "cancel-check" or "upload-fail" or "occupied")
                Assert.DoesNotContain("/operations/movefile",remote.Methods);
            if(mode is not ("success" or "cancel-promote"))
                Assert.DoesNotContain("/vfs/refresh",remote.Methods);
            Assert.Equal(src,File.ReadAllBytes(path));
        }
        finally{File.Delete(path);}
    }
}
