using System.Text.Json;

namespace EquipTrack.Data;

// Remembers which email belongs to which SMART ID number, so people can log in
// with their email. SMART itself only logs in by ID number, and passwords are
// always checked by SMART; this file never holds passwords.
// Stored in App_Data/accounts.json (one entry per account).
public class EmailDirectory
{
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);   // one writer at a time
    private readonly object _sync = new();               // guards _byEmail
    private Dictionary<string, long> _byEmail;

    public EmailDirectory(IWebHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "accounts.json");
        _byEmail = Load(_path);
    }

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    public bool TryGetIdNumber(string email, out long idNumber)
    {
        lock (_sync) return _byEmail.TryGetValue(Normalize(email), out idNumber);
    }

    // Every email -> ID link (for the admin page)
    public Dictionary<string, long> All()
    {
        lock (_sync) return new Dictionary<string, long>(_byEmail);
    }

    public bool IsEmailTaken(string email)
    {
        lock (_sync) return _byEmail.ContainsKey(Normalize(email));
    }

    // Links an email to an ID number. One email per ID: any older email for the
    // same ID is replaced.
    public async Task LinkAsync(string email, long idNumber)
    {
        var key = Normalize(email);
        if (key.Length == 0) return;

        await _lock.WaitAsync();
        try
        {
            Dictionary<string, long> copy;
            lock (_sync)
            {
                if (_byEmail.TryGetValue(key, out var existing) && existing == idNumber) return;
                copy = _byEmail.Where(kv => kv.Value != idNumber).ToDictionary(kv => kv.Key, kv => kv.Value);
                copy[key] = idNumber;
            }

            // Write to a temp file first so a crash can't leave a half-written file
            var tmp = _path + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);

            lock (_sync) _byEmail = copy;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static Dictionary<string, long> Load(string path)
    {
        if (!File.Exists(path)) return new();
        var data = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path)) ?? new();
        return data.ToDictionary(kv => Normalize(kv.Key), kv => kv.Value);
    }
}
