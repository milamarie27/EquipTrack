using System.Security.Claims;
using System.Text.Json;
using EquipTrack.Data;
using EquipTrack.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace EquipTrack.Controllers;

// The borrow page: SMART's items shown as picture cards (GET /api/items and
// /api/items/{id}/pic). The request is sent to SMART (POST /api/borrow/borrow).
[Authorize(Roles = "Borrower")]
public class BorrowController : Controller
{
    private readonly SmartApiClient _smart;
    private readonly IMemoryCache _cache;

    public BorrowController(SmartApiClient smart, IMemoryCache cache)
    {
        _smart = smart;
        _cache = cache;
    }

    // GET /Borrow
    [HttpGet]
    public async Task<IActionResult> Index(int? item)
    {
        var model = new BorrowViewModel { DueDate = DateTime.Today.AddDays(3) };
        if (item.HasValue) model.ItemIds.Add(item.Value);
        await FillFormAsync(model);
        return View(model);
    }

    // POST /Borrow
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(BorrowViewModel model)
    {
        var items = await FillFormAsync(model);
        if (items == null) return View(model);   // SMART unreachable; message already set

        // Selected items (SMART borrowlist ids), each with its own quantity
        var selected = model.ItemIds.Distinct()
            .Select(id => items.FirstOrDefault(i => i.Id == id))
            .Where(i => i != null)
            .Select(i => (Item: i!, Qty: model.QuantityFor(i!.Id)))
            .ToList();

        if (selected.Count == 0)
            ModelState.AddModelError("", "Please choose at least one item.");

        foreach (var (item, qty) in selected)
        {
            if (qty > item.Stock)
                ModelState.AddModelError("", item.Stock > 0
                    ? $"{item.Name}: only {item.Stock} available."
                    : $"{item.Name} is no longer available.");
            else if (qty > 100)
                ModelState.AddModelError("", $"{item.Name}: quantity is too high.");
        }

        if (model.DueDate.HasValue && model.DueDate.Value.Date < DateTime.Today)
            ModelState.AddModelError(nameof(model.DueDate), "Due date cannot be in the past.");

        if (!long.TryParse(User.FindFirstValue("IdNumber"), out var studentId))
            ModelState.AddModelError("", "Your session is out of date. Please log out and log in again.");

        if (!ModelState.IsValid) return View(model);

        // SMART takes one item per request, so send one request per selected item
        var sent = new List<SentItem>();
        foreach (var (item, qty) in selected)
        {
            var result = await _smart.CreateRequestAsync(studentId, item.Id, qty, model.DueDate!.Value);
            sent.Add(new SentItem(item.Name, qty, result.Ok, result.Message));
        }

        if (sent.All(s => !s.Ok))
        {
            foreach (var s in sent) ModelState.AddModelError("", $"{s.Name}: {s.Message}");
            return View(model);
        }

        TempData["Sent"] = JsonSerializer.Serialize(sent);
        return RedirectToAction(nameof(Success));
    }

    // GET /Borrow/Success
    [HttpGet]
    public IActionResult Success()
    {
        var json = TempData["Sent"] as string;
        var sent = json == null ? new List<SentItem>() : JsonSerializer.Deserialize<List<SentItem>>(json) ?? new();
        return View(sent);
    }

    // GET /Borrow/Pic/263 - the item's picture, fetched from SMART and kept in memory
    // for an hour (SMART's pictures are large, so each one is downloaded only once).
    [HttpGet]
    [ResponseCache(Duration = 86400, Location = ResponseCacheLocation.Client)]
    public async Task<IActionResult> Pic(int id)
    {
        var pic = await _cache.GetOrCreateAsync($"pic:{id}", async entry =>
        {
            var result = await _smart.GetItemPictureAsync(id);
            entry.AbsoluteExpirationRelativeToNow = result == null ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1);
            entry.Size = result?.Data.Length ?? 1;
            return result;
        });
        return pic == null ? NotFound() : File(pic.Value.Data, pic.Value.ContentType);
    }

    // Loads SMART's items for the picture cards. Returns null if SMART can't be reached.
    private async Task<List<SmartItem>?> FillFormAsync(BorrowViewModel model)
    {
        model.BorrowerInfo =
            $"{User.Identity?.Name} · {User.FindFirstValue("Section")}";

        var result = await _smart.GetItemsAsync();
        if (!result.Ok)
        {
            model.LoadError = result.Message;
            return null;
        }

        var items = result.Value!;
        // Available items first, then out-of-stock ones (shown greyed out)
        model.Items = items
            .OrderBy(i => i.Stock > 0 ? 0 : 1)
            .ThenBy(i => i.Name)
            .ToList();
        return items;
    }
}
