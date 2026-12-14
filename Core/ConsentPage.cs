using System.Text;

namespace FraDrive.Core;

public static class ConsentPage
{
    // Only the boolean supplied by the local OAuth server enters the template.
    public static string OneDriveTemplate() =>
        "{{if .OK}}" + Body(true, "OneDrive") + "{{else}}" + Body(false, "OneDrive") + "{{end}}";

    static string Body(bool accepted, string provider)
    {
        // Never reflect callback parameters. Receipt is not proof of a successful mount.
        var title = accepted ? "Autorização recebida" : "Autorização não concluída";
        var message = accepted ? $"Volte ao FraDrive para conferir a conexão com o {provider}."
            : "Volte ao FraDrive para tentar novamente.";
        var redirect = accepted ? """
            const site = 'https://fradrive.fracommander.uk/autorizado/';
            const check = new Image();
            check.referrerPolicy = 'no-referrer';
            const expiry = setTimeout(()=>{check.onload=null;window.close()}, 2500);
            check.onload=()=>{clearTimeout(expiry);location.replace(site)};
            check.src = site+'disponivel.ico';
            """ : "";
        return $$"""
            <!doctype html><html lang="pt-BR"><meta charset="utf-8">
            <meta name="referrer" content="no-referrer">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src https://fradrive.fracommander.uk; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <title>{{title}} | FraDrive</title>
            <style>
            body{margin:0;min-height:100vh;display:grid;place-items:center;background:#090f20;color:#f7faff;font:16px/1.55 'Segoe UI',sans-serif}
            main{padding:2.4rem;margin:1rem;max-width:25rem;text-align:center;border:1px solid #304062;border-radius:22px;background:#111c34}
            strong{letter-spacing:.08em;color:#79dbff}h1{font-size:1.65rem;margin:0}
            b{display:block;font-size:3rem;color:{{(accepted ? "#52e6c2" : "#ffbf72")}}}
            p,small{color:#c5d1e9}
            small{display:block;margin-top:1rem}
            </style><main><strong>FraDrive</strong><b aria-hidden="true">{{(accepted ? "✓" : "!")}}</b>
            <h1>{{title}}</h1><p>{{message}}</p>
            <small>Feche esta aba com Ctrl + W ou pelo × da aba.</small></main>
            <script>
            try{history.replaceState(null,'','/');}catch{}
            {{redirect}}
            </script></html>
            """;
    }

    public static byte[] Response(bool accepted)
    {
        var body = Body(accepted, "Google Drive");
        var status = accepted ? "200 OK" : "400 Bad Request";
        return Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nCache-Control: no-store\r\n" +
            "Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; img-src https://fradrive.fracommander.uk; style-src 'unsafe-inline'; script-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'\r\n" +
            $"Content-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
    }
}
