using System.Security.Claims;
using System.Security.Cryptography;
using EquipTrack.Data;
using EquipTrack.ViewModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace EquipTrack.Controllers;

// Borrowers only use EQUIPTRACK (SMART is for the admin). Their accounts are stored
// in SMART, which only logs in by ID number, so EQUIPTRACK keeps an email -> ID link
// (EmailDirectory) made at registration and asks SMART to check the password.
public class AccountController : Controller
{
    private readonly SmartApiClient _smart;
    private readonly EmailDirectory _emails;

    public AccountController(SmartApiClient smart, EmailDirectory emails)
    {
        _smart = smart;
        _emails = emails;
    }

    // ---------- REGISTER ----------
    [HttpGet]
    public IActionResult Register()
    {
        if (User.IsInRole("Borrower")) return RedirectToAction("Index", "MyItems");
        return View(new RegisterViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (ModelState.IsValid && _emails.IsEmailTaken(model.Email))
            ModelState.AddModelError(nameof(model.Email), "This email already has an account. Please log in.");
        if (!ModelState.IsValid) return View(model);

        // SMART needs a numeric ID for every account. Borrowers don't enter one, so
        // EQUIPTRACK makes one: 9 digits starting with 9, to stay clear of real
        // student IDs. If SMART says it's taken, try another.
        string? idNumber = null;
        SmartResult signup = new(false, "Could not create your account. Please try again.");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var candidate = RandomNumberGenerator.GetInt32(900_000_000, 1_000_000_000).ToString();
            signup = await _smart.SignupAsync(new SmartSignup
            {
                IdNumber = candidate,
                FirstName = model.FirstName.Trim(),
                LastName = model.LastName.Trim(),
                MiddleName = model.MiddleName?.Trim() ?? "",
                Phone = "",   // SMART requires the field but accepts it empty
                Email = model.Email.Trim(),
                Section = model.Section.Trim(),
                Password = model.Password,
            });
            if (signup.Ok) { idNumber = candidate; break; }
            if (!signup.Message.Contains("Already Registered", StringComparison.OrdinalIgnoreCase)) break;
        }
        if (idNumber == null)
        {
            ModelState.AddModelError("", signup.Message);
            return View(model);
        }

        await _emails.LinkAsync(model.Email, long.Parse(idNumber));

        // Account created in SMART: log in right away
        var login = await _smart.LoginAsync(idNumber, model.Password);
        if (!login.Ok)
        {
            TempData["Info"] = "Account created. Please log in.";
            return RedirectToAction(nameof(Login));
        }

        await SignInAsync(idNumber, login.Value!);
        return RedirectToAction("Index", "MyItems");
    }

    // ---------- LOGIN (email + password) ----------
    [HttpGet]
    public IActionResult Login()
    {
        if (User.IsInRole("Borrower")) return RedirectToAction("Index", "MyItems");
        return View(new LoginViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        const string wrong = "Wrong email or password.";

        if (!_emails.TryGetIdNumber(model.Email, out var idNumber))
        {
            ModelState.AddModelError(nameof(model.Password), wrong);
            return View(model);
        }

        var login = await _smart.LoginAsync(idNumber.ToString(), model.Password);
        if (!login.Ok)
        {
            // SMART says "Invalid ID Number or Password." - borrowers never see ID login
            ModelState.AddModelError(nameof(model.Password),
                login.Message.Contains("ID Number") ? wrong : login.Message);
            return View(model);
        }

        await SignInAsync(idNumber.ToString(), login.Value!);
        return RedirectToAction("Index", "MyItems");
    }

    // ---------- LOGOUT ----------
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        // Ask the browser to drop any pages it cached, so Back can't show them
        Response.Headers["Clear-Site-Data"] = "\"cache\"";
        return RedirectToAction(nameof(Login));
    }

    // ---------- STATUS ----------
    // GET /Account/Status - account pages call this whenever they're shown
    // (including after pressing Back) and go to Login if this says logged out.
    [HttpGet]
    public IActionResult Status() => Json(new { loggedIn = User.IsInRole("Borrower") });

    private async Task SignInAsync(string idNumber, SmartStudent person)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, person.Id.ToString()),
            new(ClaimTypes.Name, $"{person.FirstName} {person.LastName}".Trim()),
            new(ClaimTypes.Email, person.Email ?? ""),
            new("IdNumber", idNumber),                 // sent to SMART as the borrower's ID
            new("Section", person.Section ?? ""),
            new(ClaimTypes.Role, "Borrower"),
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }
}
