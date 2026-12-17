using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Taye.WebAPI.Services;

// One process owns this directory. Keep it on local durable storage and do not share it between instances.
internal sealed class RememberedFamilySessions
{
    private const int Limit = 64;
    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly object _lock = new();
    private readonly string _file;
    private Dictionary<string, Entry> _sessions;

    public RememberedFamilySessions(string directory)
    {
        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("FamilyAuth:SessionDirectory must be an absolute path.");
        DirectoryPath = Path.GetFullPath(directory);
        if (!Directory.Exists(DirectoryPath))
            throw new InvalidOperationException("Create FamilyAuth:SessionDirectory privately before starting.");
        VerifyPrivatePath(DirectoryPath, PrivateDirectory);
        KeyDirectory = Path.Combine(DirectoryPath, "keys");
        if (!OperatingSystem.IsWindows())
            Directory.CreateDirectory(KeyDirectory, PrivateDirectory);
        else
            Directory.CreateDirectory(KeyDirectory);
        VerifyPrivatePath(KeyDirectory, PrivateDirectory);

        _file = Path.Combine(DirectoryPath, "sessions.json");
        if (File.Exists(_file))
        {
            VerifyPrivatePath(_file, PrivateFile);
            if (new FileInfo(_file).Length > 65_536)
                throw new InvalidOperationException("Remembered session state exceeds its bounds.");
            _sessions = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_file))
                ?? throw new InvalidOperationException("Remembered session state is invalid.");
            if (_sessions.Count > Limit || _sessions.Any(item => !Guid.TryParseExact(item.Key, "N", out _) ||
                item.Value?.TokenHash is not { Length: 64 } || item.Value.TokenHash.Any(c => !Uri.IsHexDigit(c))))
                throw new InvalidOperationException("Remembered session state is invalid.");
        }
        else
        {
            _sessions = [];
        }
    }

    public string DirectoryPath { get; }
    public string KeyDirectory { get; }

    public bool IsActive(string id, DateTimeOffset now)
    {
        lock (_lock)
            return _sessions.TryGetValue(id, out var entry) && entry.Expires > now;
    }

    public bool Create(string id, string refreshToken, DateTimeOffset expires, DateTimeOffset now)
    {
        lock (_lock)
        {
            var next = _sessions.Where(item => item.Value.Expires > now).ToDictionary();
            if (next.Count >= Limit) return false;
            next.Add(id, new Entry(Digest(refreshToken), expires));
            Save(next);
            return true;
        }
    }

    public bool Rotate(string id, string token, string replacement, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var entry) || entry.Expires <= now || !Matches(entry, token))
                return false;
            var next = new Dictionary<string, Entry>(_sessions)
            {
                [id] = entry with { TokenHash = Digest(replacement) },
            };
            Save(next);
            return true;
        }
    }

    public void Revoke(string id, string? refreshToken)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(id, out var entry) || (refreshToken is not null && !Matches(entry, refreshToken)))
                return;
            var next = new Dictionary<string, Entry>(_sessions);
            next.Remove(id);
            Save(next);
        }
    }

    private static bool Matches(Entry entry, string token) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromHexString(entry.TokenHash), SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));

    private void Save(Dictionary<string, Entry> next)
    {
        var temporary = Path.Combine(DirectoryPath, $".sessions-{Guid.NewGuid():N}.tmp");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = PrivateFile;
            using (var stream = new FileStream(temporary, options))
            {
                JsonSerializer.Serialize(stream, next);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _file, overwrite: true);
            _sessions = next;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void VerifyPrivatePath(string path, UnixFileMode mode)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
            (!OperatingSystem.IsWindows() && File.GetUnixFileMode(path) != mode))
            throw new InvalidOperationException("Family session paths must not be links and must be private (0700 directory, 0600 file).");
    }

    private sealed record Entry(string TokenHash, DateTimeOffset Expires);
}
