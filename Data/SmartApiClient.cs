using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EquipTrack.Data;

// Talks to SMART's API. SMART's address is in appsettings.json -> Smart:BaseUrl.
// EQUIPTRACK only signs students in and CREATES borrow requests; SMART stores
// them and the admin approves them in SMART.
public class SmartApiClient
{
    private readonly HttpClient _http;
    private readonly ILogger<SmartApiClient> _logger;

    public SmartApiClient(HttpClient http, ILogger<SmartApiClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    // ---------- POST /api/auth/signup ----------
    public async Task<SmartResult> SignupAsync(SmartSignup data)
    {
        return await SendAsync(() => _http.PostAsJsonAsync("api/auth/signup", data), async res =>
            new SmartResult(res.IsSuccessStatusCode, await ReadMessageAsync(res, "Signup failed.")),
            msg => new SmartResult(false, msg));
    }

    // ---------- POST /api/auth/login ----------
    public async Task<SmartResult<SmartStudent>> LoginAsync(string idNumber, string password)
    {
        var body = new { id_Number = idNumber, password };
        return await SendAsync(() => _http.PostAsJsonAsync("api/auth/login", body), async res =>
        {
            if (!res.IsSuccessStatusCode)
                return new SmartResult<SmartStudent>(false,
                    await ReadMessageAsync(res, "Invalid ID Number or Password."), null);

            var login = await res.Content.ReadFromJsonAsync<SmartLoginResponse>();
            return new SmartResult<SmartStudent>(login?.Student != null, login?.Message ?? "", login?.Student);
        }, msg => new SmartResult<SmartStudent>(false, msg, null));
    }

    // ---------- GET /api/items ----------
    // (SMART's /api/borrow/list returns 404; /api/items has the item id, name and stock)
    public async Task<SmartResult<List<SmartItem>>> GetItemsAsync()
    {
        return await SendAsync(() => _http.GetAsync("api/items"), async res =>
        {
            if (!res.IsSuccessStatusCode)
                return new SmartResult<List<SmartItem>>(false,
                    await ReadMessageAsync(res, "Could not load the equipment list."), null);

            var items = await res.Content.ReadFromJsonAsync<List<SmartItem>>() ?? new();
            return new SmartResult<List<SmartItem>>(true, "", items);
        }, msg => new SmartResult<List<SmartItem>>(false, msg, null));
    }

    // ---------- GET /api/items/{id}/pic ----------
    // Returns the picture bytes and type, or null if the item has none / SMART is down.
    public async Task<(byte[] Data, string ContentType)?> GetItemPictureAsync(int itemId)
    {
        try
        {
            using var res = await _http.GetAsync($"api/items/{itemId}/pic");
            if (!res.IsSuccessStatusCode) return null;
            var type = res.Content.Headers.ContentType?.MediaType ?? "image/png";
            if (!type.StartsWith("image/")) return null;
            return (await res.Content.ReadAsByteArrayAsync(), type);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Could not load picture for item {ItemId} from SMART", itemId);
            return null;
        }
    }

    // ---------- POST /api/borrow/borrow ----------
    // Same call the SMART mobile app makes (BorrowController.CreateBorrow in SMART).
    // SMART saves it with status 3 (reserved) and notifies the admin.
    // No deadline is sent: the admin sets the due date in SMART.
    public async Task<SmartResult> CreateRequestAsync(long studentId, int itemId, int quantity)
    {
        var body = new
        {
            studentId,
            itemId,
            quantity,
            statusId = 3,   // required by SMART's model; SMART always saves 3 anyway
        };
        return await SendAsync(() => _http.PostAsJsonAsync("api/borrow/borrow", body), async res =>
            new SmartResult(res.IsSuccessStatusCode,
                await ReadMessageAsync(res, res.IsSuccessStatusCode ? "Request sent." : "Your request could not be sent. Please try again.")),
            msg => new SmartResult(false, msg));
    }

    // ---------- GET /api/borrow/{reserved|borrowed|returned}/{studentId} ----------
    // SMART's own per-student lists (the ones its mobile app shows).
    //   reserved -> borrow status 3 (request) and 6 (accepted, waiting to be claimed)
    //   borrowed -> status 1 and 5
    //   returned -> status 2
    public async Task<SmartResult<List<SmartRecord>>> GetMyItemsAsync(long studentId)
    {
        var all = new List<SmartRecord>();
        foreach (var list in new[] { "reserved", "borrowed", "returned" })
        {
            var result = await SendAsync(() => _http.GetAsync($"api/borrow/{list}/{studentId}"), async res =>
            {
                if (!res.IsSuccessStatusCode)
                    return new SmartResult<List<SmartRecord>>(false,
                        await ReadMessageAsync(res, "Could not load your items."), null);
                var rows = await res.Content.ReadFromJsonAsync<List<SmartRecord>>() ?? new();
                return new SmartResult<List<SmartRecord>>(true, "", rows);
            }, msg => new SmartResult<List<SmartRecord>>(false, msg, null));

            if (!result.Ok) return result;   // show the error rather than a half-empty dashboard

            foreach (var r in result.Value!)
            {
                r.Tab = list switch
                {
                    // accepting a request creates a record, so record_id = approved, waiting to be claimed
                    "reserved" => r.HasRecord ? "To Be Claimed" : "Reserved",
                    "borrowed" => "Borrowed",
                    _ => "Returned",
                };
                all.Add(r);
            }
        }
        // Items the borrower already returned but the admin hasn't confirmed yet
        // (status "returnpending"). SMART's per-student lists leave these out, so read
        // them from the admin's Pending Return list and keep only this borrower's.
        var pending = await SendAsync(() => _http.GetAsync("api/record/list?filter=pending"), async res =>
        {
            if (!res.IsSuccessStatusCode) return new List<SmartPendingRecord>();
            return await res.Content.ReadFromJsonAsync<List<SmartPendingRecord>>() ?? new();
        }, _ => new List<SmartPendingRecord>());

        foreach (var p in pending.Where(p => p.IdNumber == studentId))
        {
            all.Add(new SmartRecord
            {
                Id = -p.Id,                       // record id, not a borrow id (no buttons use it)
                Name = p.IssuedItem,
                Quantity = p.Quantity,
                Status = "Return pending",
                Tab = "Borrowed",
                ReturnPending = true,
                DueFallback = DateTime.TryParse(p.DueDate, out var due) ? due : null,
                RequestedFallback = DateTime.TryParse(p.DateIssued, out var issued) ? issued : null,
            });
        }

        return new SmartResult<List<SmartRecord>>(true, "", all);
    }

    // ---------- GET /api/record/list?filter={borrowed|returned|pending} ----------
    // Every borrower's records (for the admin page). Includes name and section.
    public async Task<SmartResult<List<SmartPendingRecord>>> GetRecordListAsync(string filter)
    {
        return await SendAsync(() => _http.GetAsync($"api/record/list?filter={filter}"), async res =>
        {
            if (!res.IsSuccessStatusCode)
                return new SmartResult<List<SmartPendingRecord>>(false,
                    await ReadMessageAsync(res, "Could not load the borrow records."), null);
            var rows = await res.Content.ReadFromJsonAsync<List<SmartPendingRecord>>() ?? new();
            return new SmartResult<List<SmartPendingRecord>>(true, "", rows);
        }, msg => new SmartResult<List<SmartPendingRecord>>(false, msg, null));
    }

    // ---------- GET /api/borrow/reserved/{studentId} ----------
    // One borrower's requests and approved-but-unclaimed items (for the admin page).
    public async Task<SmartResult<List<SmartRecord>>> GetReservedAsync(long studentId)
    {
        return await SendAsync(() => _http.GetAsync($"api/borrow/reserved/{studentId}"), async res =>
        {
            if (!res.IsSuccessStatusCode)
                return new SmartResult<List<SmartRecord>>(false,
                    await ReadMessageAsync(res, "Could not load requests."), null);
            var rows = await res.Content.ReadFromJsonAsync<List<SmartRecord>>() ?? new();
            foreach (var r in rows) r.Tab = r.HasRecord ? "To Be Claimed" : "Reserved";
            return new SmartResult<List<SmartRecord>>(true, "", rows);
        }, msg => new SmartResult<List<SmartRecord>>(false, msg, null));
    }

    // ---------- POST /api/borrow/return/{borrowId} ----------
    // Same call the SMART app makes. Reason 5 = "Done Using": SMART sets the borrow to
    // "returnpending" and the admin confirms it in the Pending Return tab.
    // NOTE: SMART doesn't check who owns the borrow, so callers must check first.
    public async Task<SmartResult> ReturnItemAsync(int borrowId)
    {
        var body = new { returnReasonId = 5 };
        return await SendAsync(() => _http.PostAsJsonAsync($"api/borrow/return/{borrowId}", body), async res =>
            new SmartResult(res.IsSuccessStatusCode,
                await ReadMessageAsync(res, res.IsSuccessStatusCode ? "Returned." : "Your return could not be sent. Please try again.")),
            msg => new SmartResult(false, msg));
    }

    // ---------- helpers ----------

    // Runs the HTTP call and turns "SMART is not running" into a friendly message
    private const string Unreachable = "Can't connect to the server right now. Please try again later.";

    private async Task<T> SendAsync<T>(Func<Task<HttpResponseMessage>> call,
        Func<HttpResponseMessage, Task<T>> handle, Func<string, T> onFail)
    {
        try
        {
            using var res = await call();
            return await handle(res);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogError(ex, "Call to SMART at {BaseUrl} failed", _http.BaseAddress);
            return onFail(Unreachable);
        }
    }

    private static async Task<string> ReadMessageAsync(HttpResponseMessage res, string fallback)
    {
        try
        {
            var body = await res.Content.ReadFromJsonAsync<SmartMessage>();
            if (!string.IsNullOrWhiteSpace(body?.Message)) return body.Message;
        }
        catch (Exception) { /* not JSON */ }

        return res.StatusCode == HttpStatusCode.NotFound
            ? "Something went wrong. Please try again later."
            : fallback;
    }

    private class SmartMessage
    {
        [JsonPropertyName("message")] public string? Message { get; set; }
    }

    private class SmartLoginResponse : SmartMessage
    {
        [JsonPropertyName("student")] public SmartStudent? Student { get; set; }
    }
}

public record SmartResult(bool Ok, string Message);

public record SmartResult<T>(bool Ok, string Message, T? Value) : SmartResult(Ok, Message);

public class SmartSignup
{
    [JsonPropertyName("id_Number")]   public string IdNumber { get; set; } = "";
    [JsonPropertyName("first_Name")]  public string FirstName { get; set; } = "";
    [JsonPropertyName("last_Name")]   public string LastName { get; set; } = "";
    [JsonPropertyName("middle_Name")] public string MiddleName { get; set; } = "";
    [JsonPropertyName("phone")]       public string Phone { get; set; } = "";
    [JsonPropertyName("email")]       public string Email { get; set; } = "";
    [JsonPropertyName("section")]     public string Section { get; set; } = "";
    [JsonPropertyName("password")]    public string Password { get; set; } = "";
}

public class SmartStudent
{
    [JsonPropertyName("id")]         public int Id { get; set; }
    [JsonPropertyName("firstName")]  public string FirstName { get; set; } = "";
    [JsonPropertyName("lastName")]   public string LastName { get; set; } = "";
    [JsonPropertyName("middleName")] public string? MiddleName { get; set; }
    [JsonPropertyName("email")]      public string? Email { get; set; }
    [JsonPropertyName("phone")]      public string? Phone { get; set; }
    [JsonPropertyName("section")]    public string? Section { get; set; }
}

// One row from SMART's /api/borrow/{reserved|borrowed|returned}/{studentId}.
// Dates are read loosely: SMART sends ISO dates, "MM/dd/yyyy HH:mm:ss", or nothing.
public class SmartRecord
{
    [JsonPropertyName("id")]           public int Id { get; set; }
    [JsonPropertyName("name")]         public string? Name { get; set; }
    [JsonPropertyName("quantity")]     public int Quantity { get; set; }
    [JsonPropertyName("status")]       public string? Status { get; set; }
    [JsonPropertyName("date")]         public JsonElement DateRaw { get; set; }
    [JsonPropertyName("deadline")]     public JsonElement DeadlineRaw { get; set; }
    [JsonPropertyName("datereturned")] public JsonElement DateReturnedRaw { get; set; }
    [JsonPropertyName("record_id")]    public JsonElement RecordIdRaw { get; set; }

    // Set by SmartApiClient from which SMART list the row came from
    [JsonIgnore] public string Tab { get; set; } = "Reserved";
    [JsonIgnore] public bool ReturnPending { get; set; }
    [JsonIgnore] public DateTime? DueFallback { get; set; }
    [JsonIgnore] public DateTime? RequestedFallback { get; set; }

    [JsonIgnore] public DateTime? Requested => ToDate(DateRaw) ?? RequestedFallback;
    [JsonIgnore] public DateTime? Due => ToDate(DeadlineRaw) ?? DueFallback;
    [JsonIgnore] public DateTime? Returned => ToDate(DateReturnedRaw);
    [JsonIgnore] public bool HasRecord => RecordIdRaw.ValueKind == JsonValueKind.Number;
    [JsonIgnore] public bool IsOverdue => Tab == "Borrowed" && !ReturnPending && Due is { } d && d.Date < DateTime.Today;

    private static readonly string[] Formats =
        { "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd", "MM/dd/yyyy HH:mm:ss", "M/d/yyyy h:mm:ss tt", "MM/dd/yyyy" };

    private static DateTime? ToDate(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.String) return null;
        var s = e.GetString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateTime.TryParseExact(s, Formats, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d)) return d;
        return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out d) ? d : null;
    }
}

// One row from SMART's /api/record/list?filter=borrowed|returned|pending (every
// borrower's records, as the SMART admin sees them)
public class SmartPendingRecord
{
    [JsonPropertyName("id")]           public int Id { get; set; }
    [JsonPropertyName("id_number")]    public long? IdNumber { get; set; }
    [JsonPropertyName("name")]         public string? BorrowerName { get; set; }
    [JsonPropertyName("year_section")] public string? Section { get; set; }
    [JsonPropertyName("issued_item")] public string? IssuedItem { get; set; }
    [JsonPropertyName("quantity")]    public int Quantity { get; set; }
    [JsonPropertyName("date_issued")] public string? DateIssued { get; set; }
    [JsonPropertyName("due_date")]    public string? DueDate { get; set; }
}

public class SmartItem
{
    [JsonPropertyName("id")]        public int Id { get; set; }              // borrowlist id (confirmed), sent as "itemid"
    [JsonPropertyName("raw_name")]  public string RawName { get; set; } = "";
    [JsonPropertyName("name")]      public string Name { get; set; } = "";
    [JsonPropertyName("stock")]     public int Stock { get; set; }
    [JsonPropertyName("has_image")] public bool HasImage { get; set; }
}
