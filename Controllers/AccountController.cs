using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public AccountController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public IActionResult Login()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            if (string.Equals(User.FindFirst("MustChangePassword")?.Value, "true", StringComparison.OrdinalIgnoreCase))
                return RedirectToAction(nameof(ChangePassword));

            return RedirectToAction("Index", User.IsInRole("comprador") ? "Comprador" : (User.IsInRole("admin") || User.IsInRole("supervisor") ? "Admin" : "Bodega"));
        }
        return View(new LoginViewModel());
    }

    [HttpPost]
    [EnableRateLimiting("login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return View(model);

        var username = model.Username.Trim();
        var user = await _db.Users.FirstOrDefaultAsync(x => x.Username.ToLower() == username.ToLower(), cancellationToken);

        if (user == null)
        {
            TempData["Error"] = "Usuario o contraseña incorrectos.";
            return View(model);
        }

        if (user.LockedUntil.HasValue && user.LockedUntil.Value > DateTime.Now)
        {
            TempData["Error"] = $"Usuario bloqueado hasta {user.LockedUntil:yyyy-MM-dd HH:mm}.";
            return View(model);
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedAttempts += 1;
            if (user.FailedAttempts >= 5)
            {
                user.FailedAttempts = 0;
                user.LockedUntil = DateTime.Now.AddMinutes(15);
            }
            await _db.SaveChangesAsync(cancellationToken);
            TempData["Error"] = "Usuario o contraseña incorrectos.";
            return View(model);
        }

        user.FailedAttempts = 0;
        user.LockedUntil = null;
        await _db.SaveChangesAsync(cancellationToken);

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, user.Rol),
            new("Nombre", user.Nombre),
            new("Bodega", user.Bodega ?? ""),
            new("Email", user.Email ?? ""),
            new("MustChangePassword", user.ForcePasswordChange ? "true" : "false")
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));

        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = user.Username,
            Accion = "login",
            Detalle = $"Inicio de sesión como {user.Rol}"
        });
        await _db.SaveChangesAsync(cancellationToken);

        if (user.ForcePasswordChange)
        {
            TempData["Info"] = "Debes cambiar tu contraseña antes de continuar.";
            return RedirectToAction(nameof(ChangePassword));
        }

        return RedirectToAction("Index", user.Rol == "comprador" ? "Comprador" : (user.Rol == "admin" || user.Rol == "supervisor" ? "Admin" : "Bodega"));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return RedirectToAction("Login");
    }

    [HttpGet]
    public IActionResult ChangePassword()
    {
        if (User.Identity?.IsAuthenticated != true) return RedirectToAction("Login");
        return View(new ChangePasswordViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model, CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated != true) return RedirectToAction("Login");
        if (!ModelState.IsValid) return View(model);

        var username = User.Identity!.Name!;
        var user = await _db.Users.FirstAsync(x => x.Username == username, cancellationToken);
        var verify = _hasher.VerifyHashedPassword(user, user.PasswordHash, model.Actual);

        if (verify == PasswordVerificationResult.Failed)
        {
            TempData["Error"] = "La contraseña actual no es correcta.";
            return View(model);
        }

        if (model.Nueva.Length < 8)
        {
            TempData["Error"] = "La nueva contraseña debe tener al menos 8 caracteres.";
            return View(model);
        }

        if (model.Nueva != model.Confirmacion)
        {
            TempData["Error"] = "La confirmación no coincide.";
            return View(model);
        }

        user.PasswordHash = _hasher.HashPassword(user, model.Nueva);
        user.ForcePasswordChange = false;
        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = user.Username,
            Accion = "cambio_password",
            Detalle = "Actualizó su contraseña"
        });
        await _db.SaveChangesAsync(cancellationToken);
        await HttpContext.SignOutAsync();

        TempData["Success"] = "Contraseña actualizada correctamente. Inicia sesión de nuevo con tu nueva clave.";
        return RedirectToAction(nameof(Login));
    }
}
