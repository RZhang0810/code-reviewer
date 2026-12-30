namespace CodeReviewer.Configuration;

public sealed class TunnelSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Host name only, without a scheme or path.</summary>
    public string Domain { get; set; } = string.Empty;
    public string AuthtokenRef { get; set; } = "ngrok-authtoken";
}
