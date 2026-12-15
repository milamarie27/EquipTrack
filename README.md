# EQUIPTRACK

A borrowing page for S.M.A.R.T. Students open it by scanning a QR code or
following a link, so they can borrow equipment without installing the SMART app.

EQUIPTRACK has no database and no admin side. Everything goes to SMART's API:

| What the student does | SMART API used |
|---|---|
| Create an account | `POST /api/auth/signup` |
| Log in (ID number + password) | `POST /api/auth/login` |
| See equipment and stock | `GET /api/items` (`id` = borrowlist id) |
| Submit a borrow request | `POST /api/borrow/request` |

The admin approves requests in SMART (`/Home/borrow`, REQUEST tab).

> **Note:** the SMART server at `192.168.3.32:8084` does not have
> `/api/borrow/request` yet (it returns 404). Until SMART has a route for creating
> borrow requests, submitting the form shows an error. When the route is known,
> change it in `Data/SmartApiClient.cs` (`CreateRequestAsync`).

## Settings (`appsettings.json`)

| Setting | What it does |
|---|---|
| `Smart:BaseUrl` | SMART's address, e.g. `http://192.168.3.32:8084` |

## Run it

```
dotnet run
```

It listens on port 5080 on all network addresses. On this PC open
`http://localhost:5080`. On phones connected to the same Wi-Fi open
`http://<this PC's IP>:5080` (find the IP with `ipconfig`). Put that address in
the QR code. If phones can't connect, allow port 5080 through Windows Firewall.

## Project layout

```
Controllers/   AccountController  - register, login, logout (through SMART)
               BorrowController   - borrow form (items from SMART, request sent to SMART)
Data/          SmartApiClient     - all calls to SMART's API
ViewModels/    form models
Views/         Razor pages
wwwroot/css/   site.css
```

## Security notes

- Passwords are checked by SMART; EQUIPTRACK never stores them.
- All forms use anti-forgery tokens.
- The site runs on plain HTTP, like SMART. Passwords are readable on the
  network while they travel. For real use, set up HTTPS.
