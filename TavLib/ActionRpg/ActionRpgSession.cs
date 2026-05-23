namespace Tav.ActionRpg;

public class ActionRpgSession
{
    public int PlayerX { get; set; }

    public int PlayerY { get; set; }

    public int MoveCooldownMs { get; set; }

    public char? PendingExitKey { get; set; }

    public string? StatusMessage { get; set; }

    public int StatusMessageMs { get; set; }
}
