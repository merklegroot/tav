namespace Tav.ActionRpg;

public class ActionRpgSession
{
    public float PlayerX { get; set; }

    public float PlayerY { get; set; }

    public int MoveCooldownMs { get; set; }

    public char? PendingExitKey { get; set; }

    public string? StatusMessage { get; set; }

    public int StatusMessageMs { get; set; }
}
