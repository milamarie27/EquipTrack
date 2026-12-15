using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace EquipTrack.ViewModels;

public class RegisterViewModel
{
    [Required(ErrorMessage = "Please enter your first name.")]
    [StringLength(50)]
    [Display(Name = "First Name")]
    public string FirstName { get; set; } = "";

    [StringLength(50)]
    [Display(Name = "Middle Name")]
    public string? MiddleName { get; set; }

    [Required(ErrorMessage = "Please enter your last name.")]
    [StringLength(50)]
    [Display(Name = "Last Name")]
    public string LastName { get; set; } = "";

    [Required(ErrorMessage = "Please enter your email.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email.")]
    [StringLength(100)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Please enter your section or department.")]
    [StringLength(50)]
    [Display(Name = "Section / Department")]
    public string Section { get; set; } = "";

    [Required(ErrorMessage = "Please enter a password.")]
    [StringLength(100, MinimumLength = 6, ErrorMessage = "Password must be at least 6 characters.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your password.")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [DataType(DataType.Password)]
    [Display(Name = "Confirm Password")]
    public string ConfirmPassword { get; set; } = "";
}

public class LoginViewModel
{
    [Required(ErrorMessage = "Please enter your email.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email.")]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Please enter your password.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";
}

public class BorrowViewModel
{
    // Selected items (SMART borrowlist ids) and how many of each: Quantities[itemId] = n
    public List<int> ItemIds { get; set; } = new();
    public Dictionary<int, int> Quantities { get; set; } = new();

    // Filled by the controller, not by the form
    [ValidateNever]
    public List<EquipTrack.Data.SmartItem> Items { get; set; } = new();

    [ValidateNever]
    public string? LoadError { get; set; }

    [ValidateNever]
    public string BorrowerInfo { get; set; } = "";

    public int QuantityFor(int itemId) => Quantities.TryGetValue(itemId, out var q) && q > 0 ? q : 1;
}

// One line on the success page: an item that was (or wasn't) sent to SMART
public record SentItem(string Name, int Quantity, bool Ok, string Message);

// Admin: one borrower in the list
public class AdminUserRow
{
    public long IdNumber { get; set; }
    public string Name { get; set; } = "";
    public string? Section { get; set; }
    public string? Email { get; set; }
    public int Reserved { get; set; }
    public int ToClaim { get; set; }
    public int Borrowed { get; set; }
    public int Overdue { get; set; }
    public int Returned { get; set; }
    public bool ReservedUnknown { get; set; }   // SMART didn't answer for this borrower's requests
}

public class AdminUsersViewModel
{
    public List<AdminUserRow> Users { get; set; } = new();
    public string? LoadError { get; set; }
}

public class AdminUserViewModel
{
    public AdminUserRow User { get; set; } = new();
    public string ActiveTab { get; set; } = "Reserved";
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<EquipTrack.Data.SmartRecord> Records { get; set; } = new();
    public string? LoadError { get; set; }
}

public class MyItemsViewModel
{
    public static readonly string[] Tabs = { "Reserved", "To Be Claimed", "Borrowed", "Returned" };

    public string ActiveTab { get; set; } = "Reserved";
    public Dictionary<string, int> Counts { get; set; } = new();
    public List<EquipTrack.Data.SmartRecord> Records { get; set; } = new();
    public string? LoadError { get; set; }
}
