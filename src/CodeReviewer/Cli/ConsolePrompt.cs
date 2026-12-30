using System.Text;
using CodeReviewer.Terminal;
using Spectre.Console;

namespace CodeReviewer.Cli;

/// <summary>Asks questions on the interactive console.</summary>
internal sealed class ConsolePrompt : IConsolePrompt
{
    public string ReadLine(string prompt, string? defaultValue = null)
    {
        WritePrompt(prompt, defaultValue is null ? null : $"[{defaultValue}]");

        // The console returns null after Ctrl+C and at the end of redirected input. Neither is an answer.
        string answer = Console.ReadLine() ?? throw new OperationCanceledException("The input ended.");
        return string.IsNullOrWhiteSpace(answer) ? defaultValue ?? string.Empty : answer.Trim();
    }

    public string? ReadSecret(string prompt)
    {
        if (Console.IsInputRedirected)
        {
            throw new InvalidOperationException(
                "Secrets are read only from an interactive console. Run the command without redirected input.");
        }

        using CancellationTokenSource cancelled = new();
        ConsoleCancelEventHandler cancel = (_, arguments) =>
        {
            arguments.Cancel = true;
            cancelled.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            // A second line of pasted text must not answer this question.
            ConsoleKeys.DiscardPending();
            WritePrompt(prompt, "[input hidden]");
            string value = ReadHidden(cancelled.Token).Trim();
            return value.Length == 0 ? null : value;
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
            Console.WriteLine();
        }
    }

    public bool Confirm(string prompt, bool defaultValue)
    {
        while (true)
        {
            string answer = ReadLine($"{prompt} [{(defaultValue ? "Y/n" : "y/N")}]");
            switch (answer.ToLowerInvariant())
            {
                case "":
                    return defaultValue;
                case "y" or "yes":
                    return true;
                case "n" or "no":
                    return false;
                default:
                    Console.WriteLine("Answer yes or no.");
                    break;
            }
        }
    }

    private static void WritePrompt(string prompt, string? note)
    {
        if (!InteractiveTerminal.IsAvailable)
        {
            Console.Write(note is null ? $"{prompt}: " : $"{prompt} {note}: ");
            return;
        }

        AnsiConsole.Write(Widgets.Parts((prompt, Palette.Title), (note is null ? string.Empty : $" {note}", Palette.Muted), (": ", null)));
    }

    private static string ReadHidden(CancellationToken cancellationToken)
    {
        StringBuilder value = new();
        while (true)
        {
            ConsoleKeyInfo key = ConsoleKeys.Wait(cancellationToken);
            if (key.Key == ConsoleKey.Enter)
            {
                return value.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                value.Length = Math.Max(0, value.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                value.Append(key.KeyChar);
            }
        }
    }
}
