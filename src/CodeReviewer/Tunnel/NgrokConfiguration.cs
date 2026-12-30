using System.Globalization;

namespace CodeReviewer.Tunnel;

/// <summary>
/// Creates the agent configuration for one HTTPS endpoint. It contains no secret: the authtoken reaches the agent
/// through its environment.
/// </summary>
internal static class NgrokConfiguration
{
    public const string EndpointName = "webhooks";

    /// <summary>
    /// Turns off the local web interface, request inspection and remote control, because only the webhook listener may
    /// be reachable. <paramref name="domain"/> must already be validated.
    /// </summary>
    public static string Create(string domain, int port) => string.Create(CultureInfo.InvariantCulture, $"""
        version: "3"
        agent:
          console_ui: false
          log: stdout
          log_format: json
          log_level: info
          web_addr: false
          inspect_db_size: -1
          remote_management: false
          update_check: false
        endpoints:
          - name: {EndpointName}
            url: https://{domain}
            upstream:
              url: http://127.0.0.1:{port}
              protocol: http1

        """);
}
