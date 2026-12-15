# EquipTrack

EquipTrack is a web page where students borrow equipment from S.M.A.R.T.
Students open it by scanning a QR code or following a link. They don't need to
install the SMART mobile app. It works on phones and on computers.

EquipTrack has no database and no admin pages of its own. Accounts, items and
borrow records are all stored in SMART, and EquipTrack reads and writes them
through SMART's API. The admin keeps using SMART to approve requests and confirm
returns.

## What students can do

1. **Create an account** with their name, section, email and password.
2. **Log in** with their email and password.
3. **Borrow items.** They search or scroll the equipment list, pick one or more
   items, set a quantity for each and send the request. The admin sets the due
   date in SMART.
4. **Track their items** in four tabs on the home page (My Items):

   | Tab | Meaning |
   |---|---|
   | Reserved | Request sent, waiting for the admin to approve it |
   | To Be Claimed | Approved; pick it up at the claim location |
   | Borrowed | In the student's hands. Overdue items are flagged |
   | Returned | Returned and confirmed by the admin |

5. **Mark an item as returned.** After bringing an item back, the student taps
   **Return**. The item shows "Return pending" until the admin confirms it in
   SMART.

## Admin

One admin account logs in on the normal Login page and sees:

- **Users:** every borrower (EquipTrack accounts plus anyone in SMART's records),
  with their section, email and how many items are Reserved, To Be Claimed,
  Borrowed (overdue shown in red) and Returned. A search box filters the list.
- **One user:** tap a user to see their items in the same tabs students see.

The admin pages are view-only. They only read from SMART, and approving requests
and confirming returns still happens in SMART.

The admin login is kept out of git:

| Where | File | Settings |
|---|---|---|
| `dotnet run` on a PC | `appsettings.Local.json` | `Admin:Email`, `Admin:PasswordHash` |
| Docker | `.env` next to `compose.yaml` | `ADMIN_EMAIL`, `ADMIN_PASSWORD_HASH` |

To set or change the password, make a hash and put it in that file:

```
dotnet run -- --hash-password "new password"
```

If no admin is set, admin login is turned off.

## How it connects to SMART

| What the student does | SMART API call |
|---|---|
| Create an account | `POST /api/auth/signup` |
| Log in | `POST /api/auth/login` |
| See items and stock | `GET /api/items` |
| See item pictures | `GET /api/items/{id}/pic` |
| Send a borrow request (one call per item) | `POST /api/borrow/borrow` |
| See their own items | `GET /api/borrow/reserved/{id}`, `/borrowed/{id}`, `/returned/{id}` |
| See returns waiting for confirmation | `GET /api/record/list?filter=pending` |
| Mark an item returned | `POST /api/borrow/return/{borrowId}` |

All of these calls are in [Data/SmartApiClient.cs](Data/SmartApiClient.cs).

### Email login

SMART only lets people log in with a numeric ID number. Students don't enter one,
so when someone registers, EquipTrack:

1. Makes a random 9-digit ID that starts with 9, so it doesn't clash with real
   student IDs.
2. Creates the account in SMART with that ID.
3. Saves the email and ID pair in `App_Data/accounts.json`.

When a student logs in, EquipTrack looks up their ID from their email, and SMART
checks the password. The file holds no passwords.

> **Important:** `App_Data/accounts.json` is not in git because it holds personal
> data. Back it up. If it is lost, students can't log in with their email any
> more, even though their accounts still exist in SMART.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A running SMART server that this computer can reach

## Settings

Change these in `appsettings.json`:

| Setting | What it does | Example |
|---|---|---|
| `Smart:BaseUrl` | SMART's address | `http://192.168.3.32:8084` |
| `Equiptrack:ClaimLocation` | Where students pick up and return items. It appears on the borrow, success and My Items pages | `Innovaire Building, Room 2` |

## Run it

```
dotnet run
```

EquipTrack listens on port **5080** on all network addresses.

- On this computer, open `http://localhost:5080`.
- On phones connected to the same Wi-Fi, open `http://<this computer's IP>:5080`.
  To find the IP, run `ipconfig`. Use this address in the QR code.
- If phones can't connect, allow port 5080 through Windows Firewall.

If SMART is down, students see "Can't connect to SMART right now" and nothing
breaks.

## Project layout

```
Controllers/
  AccountController.cs   register, log in, log out
  BorrowController.cs    borrow page, item pictures, request success page
  MyItemsController.cs   My Items tabs and the Return button
Data/
  SmartApiClient.cs      every call to SMART's API
  EmailDirectory.cs      email -> SMART ID lookup (App_Data/accounts.json)
ViewModels/              form and page models
Views/                   Razor pages (Account, Borrow, MyItems, shared layout)
wwwroot/css/site.css     styles
Program.cs               startup: SMART client, login cookie, picture cache
```

## Security notes

- SMART checks every password. EquipTrack never stores passwords.
- Students stay logged in through a cookie that lasts 8 hours and renews while
  they use the site.
- Every form has an anti-forgery token.
- SMART doesn't check who owns a borrow record when an item is returned, so
  EquipTrack lets students return only items in their own Borrowed list.
- The site uses plain HTTP, like SMART does. Passwords can be read on the network
  while they travel. Set up HTTPS before real use.
