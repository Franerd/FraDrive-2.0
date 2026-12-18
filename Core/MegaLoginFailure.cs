namespace FraDrive.Core;

public enum MegaLoginFailure { Unknown, Blocked, NotFound, TwoFactor, Throttled, Network, Rejected, TransferLimit }

public static class MegaLogin
{
    // Only return a category. Never store or echo the provider's response.
    public static MegaLoginFailure Classify(string line)
    {
        int marker = line.LastIndexOf("couldn't login:", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return MegaLoginFailure.Unknown;
        var reason = line[(marker + "couldn't login:".Length)..].Trim();
        bool Has(string text) => reason.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("user blocked")) return MegaLoginFailure.Blocked;
        if (Has("object (typically, node or user) not found")) return MegaLoginFailure.NotFound;
        if (Has("multi-factor authentication required")) return MegaLoginFailure.TwoFactor;
        if (Has("MEGA HTTP 509 transfer limit")) return MegaLoginFailure.TransferLimit;
        if (Has("rate limit") || Has("too many connections") || Has("try again")) return MegaLoginFailure.Throttled;
        if (Has("timeout") || Has("no such host") || Has("connection reset") || Has("certificate") ||
            Has("proxyconnect") || Has("deadline exceeded") || Has("connection refused")) return MegaLoginFailure.Network;
        return MegaLoginFailure.Rejected;
    }

    public static string Describe(MegaLoginFailure category) => category switch
    {
        MegaLoginFailure.Blocked => "O MEGA informou bloqueio neste login. Pause as tentativas e consulte a conta no aplicativo oficial.",
        MegaLoginFailure.NotFound => "O MEGA não encontrou o usuário ou um item necessário ao login. Confira a conta no site antes de tentar novamente.",
        MegaLoginFailure.TwoFactor => "O MEGA pediu o código de dois fatores. Use o código atual do autenticador.",
        MegaLoginFailure.TransferLimit => "MEGA HTTP 509: limite de transferência do provedor. Aguarde a liberação antes de reconectar.",
        MegaLoginFailure.Throttled => "O MEGA pediu uma pausa. Aguarde antes de tentar novamente.",
        MegaLoginFailure.Network => "Falha de comunicação com a API do MEGA. Verifique a rede e o acesso ao site.",
        _ => "O login no MEGA não foi concluído. Confira sua conta no aplicativo oficial e evite repetir tentativas."
    };
}