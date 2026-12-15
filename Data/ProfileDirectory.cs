using System.Text.Json;

namespace EquipTrack.Data;

// Name, section and email of each borrower, saved when they register or log in,
// so the admin page can show who's who (SMART's per-student lists don't include names).
// Stored in App_Data/profiles.json, keyed by SMART ID number. Never holds passwords.
public class ProfileDirectory
{
    private readonly string _path;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly object _sync = new();
    private Dictionary<long, Profile> _byId;

    public ProfileDirectory(IWebHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "profiles.json");
        _byId = File.Exists(_path)
            ? JsonSerializer.Deserialize<Dictionary<long, Profile>>(File.ReadAllText(_path)) ?? new()
            : new();
    }

    public Dictionary<long, Profile> All()
    {
        lock (_sync) return new Dictionary<long, Profile>(_byId);
    }

    public Profile? Get(long idNumber)
    {
        lock (_sync) return _byId.TryGetValue(idNumber, out var p) ? p : null;
    }

    public async Task SaveAsync(long idNumber, Profile profile)
    {
        await _lock.WaitAsync();
        try
        {
            Dictionary<long, Profile> copy;
            lock (_sync)
            {
                if (_byId.TryGetValue(idNumber, out var old) && old == profile) return;
                copy = new Dictionary<long, Profile>(_byId) { [idNumber] = profile };
            }
            var tmp = _path + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
            lock (_sync) _byId = copy;
        }
        finally
        {
            _lock.Release();
        }
    }
}

public record Profile(string Name, string Section, string Email);
