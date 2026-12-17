using System.Text;

namespace Taye.WebAPI.Services;

internal static class FamilyPasswordPrompt
{
    public static void Run()
    {
        if (Console.IsInputRedirected)
            throw new InvalidOperationException("Use a private interactive terminal.");
        var password = ReadHidden("Family password (12-256 characters, not all digits): ");
        if (!string.Equals(password, ReadHidden("Confirm family password: "), StringComparison.Ordinal) ||
            password.Length is < 12 or > 256 || password.All(char.IsDigit))
        {
            Console.Error.WriteLine("Passwords did not match or failed length/strength requirements.");
            Environment.ExitCode = 2;
            return;
        }

        Console.WriteLine(FamilyAccess.CreatePasswordHash(password));
    }

    private static string ReadHidden(string prompt)
    {
        Console.Error.Write(prompt);
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace && value.Length > 0) value.Length--;
            else if (!char.IsControl(key.KeyChar) && value.Length < 257) value.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return value.ToString();
    }
}
