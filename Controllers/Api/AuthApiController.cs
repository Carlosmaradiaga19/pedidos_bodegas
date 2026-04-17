using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Controllers.Api;

[ApiController]
[Route("api/auth")]
[IgnoreAntiforgeryToken]
public class AuthApiController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public AuthApiController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<IActionResult> Login(ApiLoginRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var username = request.Username.Trim();
        var user = await _db.Users
            .Include(x => x.BodegasAsignadas)
            .ThenInclude(x => x.Bodega)
            .FirstOrDefaultAsync(x => x.Username.ToLower() == username.ToLower(), cancellationToken);

        if (user == null)
            return Unauthorized(new { message = "Usuario o contraseña incorrectos." });

        if (user.LockedUntil.HasValue && user.LockedUntil.Value > DateTime.Now)
            return Unauthorized(new { message = $"Usuario bloqueado hasta {user.LockedUntil:yyyy-MM-dd HH:mm}." });

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            user.FailedAttempts += 1;
            if (user.FailedAttempts >= 5)
            {
                user.FailedAttempts = 0;
                user.LockedUntil = DateTime.Now.AddMinutes(15);
            }
            await _db.SaveChangesAsync(cancellationToken);
            return Unauthorized(new { message = "Usuario o contraseña incorrectos." });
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
            Accion = "api_login",
            Detalle = $"Inicio de sesión API como {user.Rol}"
        });
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new
        {
            message = user.ForcePasswordChange ? "Login correcto. Debes cambiar tu contraseña antes de continuar." : "Login correcto.",
            mustChangePassword = user.ForcePasswordChange,
            user = user.ToApiAuthUser()
        });
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var username = User.Identity?.Name;
        if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

        var user = await _db.Users
            .AsNoTracking()
            .Include(x => x.BodegasAsignadas)
            .ThenInclude(x => x.Bodega)
            .FirstOrDefaultAsync(x => x.Username == username, cancellationToken);

        if (user == null) return NotFound(new { message = "Usuario no encontrado." });
        return Ok(user.ToApiAuthUser());
    }


    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ApiChangePasswordRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var username = User.Identity?.Name;
        if (string.IsNullOrWhiteSpace(username)) return Unauthorized();

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Username == username, cancellationToken);
        if (user == null) return NotFound(new { message = "Usuario no encontrado." });

        var verify = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Actual);
        if (verify == PasswordVerificationResult.Failed)
            return BadRequest(new { message = "La contraseña actual no es correcta." });

        if (request.Nueva.Length < 8)
            return BadRequest(new { message = "La nueva contraseña debe tener al menos 8 caracteres." });

        if (request.Nueva != request.Confirmacion)
            return BadRequest(new { message = "La confirmación no coincide." });

        user.PasswordHash = _hasher.HashPassword(user, request.Nueva);
        user.ForcePasswordChange = false;
        user.FailedAttempts = 0;
        user.LockedUntil = null;

        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = user.Username,
            Accion = "api_cambio_password",
            Detalle = "Actualizó su contraseña por API"
        });
        await _db.SaveChangesAsync(cancellationToken);
        await HttpContext.SignOutAsync();

        return Ok(new { message = "Contraseña actualizada correctamente. Debes iniciar sesión de nuevo." });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var username = User.Identity?.Name ?? "";
        await HttpContext.SignOutAsync();

        _db.Bitacora.Add(new BitacoraEntry
        {
            Fecha = DateTime.Now,
            Usuario = username,
            Accion = "api_logout",
            Detalle = "Cierre de sesión API"
        });
        await _db.SaveChangesAsync(cancellationToken);

        return Ok(new { message = "Sesión cerrada." });
    }
}
