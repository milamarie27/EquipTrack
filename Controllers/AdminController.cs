using EquipTrack.Data;
using EquipTrack.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EquipTrack.Controllers;

// Admin pages (view only): every borrower and what they have borrowed.
// Only READS from SMART; nothing here changes SMART. Approving requests and
// confirming returns still happens in SMART.
[Authorize(Roles = "Admin")]
public class AdminController : Controller
{
    private readonly SmartApiClient _smart;
    private readonly EmailDirectory _emails;
    private readonly ProfileDirectory _profiles;

    public AdminController(SmartApiClient smart, EmailDirectory emails, ProfileDirectory profiles)
    {
        _smart = smart;
        _emails = emails;
        _profiles = profiles;
    }

    // GET /Admin - list of borrowers with counts per status
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var model = new AdminUsersViewModel();

        // Every borrower's borrowed / returned / return-pending records (one call each)
        var borrowedTask = _smart.GetRecordListAsync("borrowed");
        var returnedTask = _smart.GetRecordListAsync("returned");
        var pendingTask = _smart.GetRecordListAsync("pending");
        await Task.WhenAll(borrowedTask, returnedTask, pendingTask);

        var failed = new[] { borrowedTask.Result, returnedTask.Result, pendingTask.Result }.FirstOrDefault(r => !r.Ok);
        if (failed != null)
        {
            model.LoadError = failed.Message;
            return View(model);
        }

        var rows = BuildUserRows(borrowedTask.Result.Value!, returnedTask.Result.Value!, pendingTask.Result.Value!);

        // Requests and to-be-claimed items are only in SMART's per-student list,
        // so ask for each borrower (a few at a time)
        using var gate = new SemaphoreSlim(6);
        await Task.WhenAll(rows.Values.Select(async row =>
        {
            await gate.WaitAsync();
            try
            {
                var reserved = await _smart.GetReservedAsync(row.IdNumber);
                if (reserved.Ok)
                {
                    row.Reserved = reserved.Value!.Count(r => r.Tab == "Reserved");
                    row.ToClaim = reserved.Value!.Count(r => r.Tab == "To Be Claimed");
                }
                else row.ReservedUnknown = true;
            }
            finally
            {
                gate.Release();
            }
        }));

        model.Users = rows.Values
            .OrderByDescending(u => u.Overdue)
            .ThenByDescending(u => u.Reserved + u.ToClaim + u.Borrowed)
            .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return View(model);
    }

    // GET /Admin/Borrower/994228325?tab=Borrowed - one borrower's items
    [HttpGet]
    public async Task<IActionResult> Borrower(long id, string tab = "Reserved")
    {
        if (!MyItemsViewModel.Tabs.Contains(tab)) tab = "Reserved";
        var model = new AdminUserViewModel { ActiveTab = tab };

        var items = await _smart.GetMyItemsAsync(id);
        if (!items.Ok)
        {
            model.User = new AdminUserRow { IdNumber = id, Name = $"ID {id}" };
            model.LoadError = items.Message;
            return View(model);
        }

        // Name and section: saved profile first, then SMART's records
        var row = BuildUserRows(new(), new(), new()).GetValueOrDefault(id);
        if (row == null || row.Name.StartsWith("ID "))
        {
            var records = await _smart.GetRecordListAsync("returned");
            var borrowed = await _smart.GetRecordListAsync("borrowed");
            row = BuildUserRows(borrowed.Value ?? new(), records.Value ?? new(), new()).GetValueOrDefault(id)
                  ?? new AdminUserRow { IdNumber = id, Name = $"ID {id}" };
        }
        model.User = row;

        var all = items.Value!;
        model.Counts = MyItemsViewModel.Tabs.ToDictionary(t => t, t => all.Count(r => r.Tab == t));
        model.Records = all
            .Where(r => r.Tab == tab)
            .OrderByDescending(r => r.Returned ?? r.Requested ?? DateTime.MinValue)
            .ThenByDescending(r => r.Id)
            .ToList();
        return View(model);
    }

    // One row per borrower: everyone with an EQUIPTRACK account, plus anyone who
    // appears in SMART's records (e.g. borrowed through the SMART app)
    private Dictionary<long, AdminUserRow> BuildUserRows(
        List<SmartPendingRecord> borrowed, List<SmartPendingRecord> returned, List<SmartPendingRecord> pending)
    {
        var rows = new Dictionary<long, AdminUserRow>();
        AdminUserRow Row(long id) => rows.TryGetValue(id, out var r) ? r : rows[id] = new AdminUserRow { IdNumber = id };

        foreach (var (email, id) in _emails.All()) Row(id).Email = email;
        foreach (var (id, p) in _profiles.All())
        {
            var r = Row(id);
            r.Name = p.Name;
            r.Section = p.Section;
            r.Email ??= p.Email;
        }

        void Add(IEnumerable<SmartPendingRecord> list, Action<AdminUserRow, SmartPendingRecord> count)
        {
            foreach (var rec in list.Where(x => x.IdNumber.HasValue))
            {
                var r = Row(rec.IdNumber!.Value);
                if (string.IsNullOrEmpty(r.Name) && !string.IsNullOrWhiteSpace(rec.BorrowerName)) r.Name = rec.BorrowerName!;
                if (string.IsNullOrEmpty(r.Section) && !string.IsNullOrWhiteSpace(rec.Section)) r.Section = rec.Section;
                count(r, rec);
            }
        }

        Add(borrowed, (r, rec) =>
        {
            r.Borrowed++;
            if (DateTime.TryParse(rec.DueDate, out var due) && due.Date < DateTime.Today) r.Overdue++;
        });
        Add(pending, (r, _) => r.Borrowed++);   // returned by the borrower, waiting for the admin
        Add(returned, (r, _) => r.Returned++);

        foreach (var r in rows.Values.Where(r => string.IsNullOrEmpty(r.Name)))
            r.Name = $"ID {r.IdNumber}";
        return rows;
    }
}
