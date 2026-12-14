using System.Text.Json;

static class Revoke
{
    public static async Task<int> Run(HttpClient http,string id,string secret)
    {
        string token=LocalSession.Load(id);
        using var revoke=await http.PostAsync("https://oauth2.googleapis.com/revoke",
            new FormUrlEncodedContent(new Dictionary<string,string>{{"token",token}}));
        revoke.EnsureSuccessStatusCode();
        Console.WriteLine("revoke accepted");
        LocalSession.Forget(id);
        for(int n=0;n<5;n++)
        {
            await Task.Delay(2000);
            using var response=await http.PostAsync("https://oauth2.googleapis.com/token",
                new FormUrlEncodedContent(new Dictionary<string,string>{
                    ["client_id"]=id,["client_secret"]=secret,["grant_type"]="refresh_token",["refresh_token"]=token}));
            if(response.StatusCode!=System.Net.HttpStatusCode.BadRequest) continue;
            using var json=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
            if(json.RootElement.GetProperty("error").GetString()=="invalid_grant")
            {
                Console.WriteLine("old grant rejected: invalid_grant");
                return 0;
            }
        }
        return 12;
    }
}
