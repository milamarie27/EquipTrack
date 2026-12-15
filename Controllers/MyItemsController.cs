using System.Security.Claims;
using EquipTrack.Data;
using EquipTrack.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EquipTrack.Controllers;

// Landing page after login: the student's own items from SMART,
// split into Reserved / Borrowed / Returned tabs.
[Authorize(Roles = "Borrower")]
public class MyItemsController : Controller
{
    private readonly SmartApiClient _smart;

    public MyItemsController(SmartApiClient smart)
    {
        _smart = smart;
    }

    // GET /MyItems?tab=Borrowed
    [HttpGet]
    public async Task<IActionResult> Index(string tab = "Reserved")
    {
        if (!MyItemsViewModel.Tabs.Contains(tab)) tab = "Reserved";
        var model = new MyItemsViewModel { ActiveTab = tab };

        if (!long.TryParse(User.FindFirstValue("IdNumber"), out var idNumber))
        {
            model.LoadError = "Your session is out of date. Please log out and log in again.";
            return View(model);
        }

        var result = await _smart.GetMyItemsAsync(idNumber);
        if (!result.Ok)
        {
            model.LoadError = result.Message;
            return View(model);
        }

        var records = result.Value!;
        model.Counts = MyItemsViewModel.Tabs.ToDictionary(t => t, t => records.Count(r => r.Tab == t));
        model.Records = records
            .Where(r => r.Tab == tab)
            .OrderByDescending(r => r.Returned ?? r.Requested ?? DateTime.MinValue)
            .ThenByDescending(r => r.Id)
            .ToList();
        return View(model);
    }

    // POST /MyItems/Return/18 - borrower says they returned a borrowed item.
    // SMART marks it "return pending"; the admin confirms it in SMART.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Return(int id)
    {
        if (!long.TryParse(User.FindFirstValue("IdNumber"), out var idNumber))
            return RedirectToAction(nameof(Index), new { tab = "Borrowed" });

        // SMART doesn't check ownership, so only allow items in this borrower's own Borrowed list
        var mine = await _smart.GetMyItemsAsync(idNumber);
        var record = mine.Ok
            ? mine.Value!.FirstOrDefault(r => r.Id == id && r.Tab == "Borrowed" && !r.ReturnPending)
            : null;

        if (record == null)
        {
            TempData["Info"] = mine.Ok ? "That item can't be returned." : mine.Message;
            return RedirectToAction(nameof(Index), new { tab = "Borrowed" });
        }

        var result = await _smart.ReturnItemAsync(id);
        TempData["Info"] = result.Ok
            ? $"Marked {record.Quantity} × {record.Name} as returned. Waiting for the admin to confirm."
            : result.Message;
        return RedirectToAction(nameof(Index), new { tab = "Borrowed" });
    }
}
