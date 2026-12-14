using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

static class WriteProof
{
    const string Base = "https://www.googleapis.com/drive/v3/files";
    public static async Task<int> Run(HttpClient api)
    {
        async Task<string> Create(object meta)
        {
            using var r = await api.PostAsJsonAsync(Base, meta);
            r.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await r.Content.ReadAsByteArrayAsync());
            return Uri.EscapeDataString(doc.RootElement.GetProperty("id").GetString()!);
        }
        async Task DeleteCreated(string id)
        {
            using var d = await api.DeleteAsync(Base + "/" + id);
            d.EnsureSuccessStatusCode();
            using var check = await api.GetAsync(Base + "/" + id);
            if (check.StatusCode != System.Net.HttpStatusCode.NotFound) throw new IOException("cleanup");
        }
        string folder = await Create(new { name = "FraDrive-QA-" + Guid.NewGuid().ToString("N"), mimeType = "application/vnd.google-apps.folder" });
        Console.WriteLine("created disposable folder");
        string? file = null;
        try
        {
            file = await Create(new { name = "draft.bin", parents = new[] { folder }, mimeType = "application/octet-stream" });
            async Task Verify(byte[] data)
            {
                var bytes = await api.GetByteArrayAsync(Base + "/" + file + "?alt=media");
                if (!SHA256.HashData(data).SequenceEqual(SHA256.HashData(bytes))) throw new InvalidDataException();
                Console.WriteLine($"SHA256 OK {bytes.Length}");
            }
            foreach (int n in new[] { 65536, 1048576 })
            {
                var data = RandomNumberGenerator.GetBytes(n);
                using var body = new ByteArrayContent(data);
                body.Headers.ContentType = new("application/octet-stream");
                using var saved = await api.PatchAsync("https://www.googleapis.com/upload/drive/v3/files/" + file + "?uploadType=media", body);
                saved.EnsureSuccessStatusCode();
                await Verify(data);
                if (n == 1048576)
                {
                    using var renamed = await api.PatchAsJsonAsync(Base + "/" + file + "?fields=name", new { name = "final.bin" });
                    renamed.EnsureSuccessStatusCode();
                    using var info = JsonDocument.Parse(await renamed.Content.ReadAsByteArrayAsync());
                    if (info.RootElement.GetProperty("name").GetString() != "final.bin") throw new IOException();
                    Console.WriteLine("rename OK");
                    await Verify(data);
                }
            }
        }
        finally
        {
            if (file != null) await DeleteCreated(file);
            using var list = JsonDocument.Parse(await api.GetByteArrayAsync(Base + "?q=" + Uri.EscapeDataString($"'{folder}' in parents") + "&fields=files(id),nextPageToken"));
            if (list.RootElement.GetProperty("files").GetArrayLength() != 0 || list.RootElement.TryGetProperty("nextPageToken", out _))
                throw new IOException("not empty");
            await DeleteCreated(folder);
            Console.WriteLine("cleanup verified");
        }
        return 0;
    }
}
