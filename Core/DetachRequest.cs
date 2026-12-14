namespace FraDrive.Core;

// Releasing a letter leaves the upload engine running. Never use for updates.
public readonly record struct DetachRequest(string FileName, MountState State,
    bool Frozen, bool Persisted, bool EngineRunning)
{
    public bool CanAsk => Frozen && Persisted && EngineRunning && State.Current &&
        State.OpenFiles == 0 && State.Errors == 0 && State.Pending == 0 && State.Active == 1 &&
        !string.IsNullOrWhiteSpace(FileName);

    public string Message => $"Enviando {FileName}.\n\nDeseja desmontar a unidade agora? " +
        "O envio continuará em segundo plano. Se a conexão cair, a cópia local ficará pendente para retomada.";

    public bool Accept(bool confirmed, DetachRequest current) =>
        confirmed && CanAsk && current == this;
}
