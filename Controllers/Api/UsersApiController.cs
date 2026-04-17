using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PedidosBodegasNetFull.Data;
using PedidosBodegasNetFull.Models;

namespace PedidosBodegasNetFull.Controllers.Api;

[ApiController]
[Authorize(Roles = "admin")]
[Route("api/users")]
[IgnoreAntiforgeryToken]
public class UsersApiController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public UsersApiController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetUsers(CancellationToken cancellationToken)
    {
        var data = await _db.Users.AsNoTracking()
            .Include(x => x.BodegasAsignadas).ThenInclude(x => x.Bodega)
            .OrderBy(x => x.Rol).ThenBy(x => x.Nombre)
            .ToListAsync(cancellationToken);
        return Ok(data.Select(x => x.ToApiAuthUser()));
    }

    [HttpPost]
    public async Task<IActionResult> Create(ApiUserCreateRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        if (!DbInitializer.RolesUsuario.Contains(request.Rol))
            return BadRequest(new { message = "Rol no válido." });

        var username = request.Username.Trim();
        if (await _db.Users.AnyAsync(x => x.Username.ToLower() == username.ToLower(), cancellationToken))
            return Conflict(new { message = "Ese usuario ya existe." });

        if (request.Rol == "bodega" && string.IsNullOrWhiteSpace(request.Bodega))
            return BadRequest(new { message = "El usuario de bodega requiere bodega principal." });

        var entity = new AppUser
        {
            Username = username,
            Nombre = request.Nombre.Trim(),
            Rol = request.Rol,
            Bodega = request.Rol == "bodega" ? request.Bodega.Trim() : "",
            Email = request.Email?.Trim() ?? "",
            ForcePasswordChange = true
        };
        entity.PasswordHash = _hasher.HashPassword(entity, request.Password);
        _db.Users.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        await ReplaceAssignmentsAsync(entity.Id, request.AssignedBodegaIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        var user = await _db.Users.AsNoTracking().Include(x => x.BodegasAsignadas).ThenInclude(x => x.Bodega).FirstAsync(x => x.Id == entity.Id, cancellationToken);
        return Created($"/api/users/{user.Id}", user.ToApiAuthUser());
    }

    [HttpPut("{id:int}/assignments")]
    public async Task<IActionResult> UpdateAssignments(int id, [FromBody] List<int> assignedBodegaIds, CancellationToken cancellationToken)
    {
        var user = await _db.Users.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (user == null) return NotFound(new { message = "Usuario no encontrado." });
        await ReplaceAssignmentsAsync(id, assignedBodegaIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return Ok(new { message = "Asignaciones actualizadas correctamente." });
    }

    private async Task ReplaceAssignmentsAsync(int userId, List<int>? bodegaIds, CancellationToken cancellationToken)
    {
        var ids = (bodegaIds ?? new()).Distinct().ToList();
        var current = await _db.UserBodegaAssignments.Where(x => x.UserId == userId).ToListAsync(cancellationToken);
        _db.UserBodegaAssignments.RemoveRange(current.Where(x => !ids.Contains(x.BodegaId)));
        var currentIds = current.Select(x => x.BodegaId).ToHashSet();
        foreach (var id in ids)
        {
            if (!currentIds.Contains(id))
                _db.UserBodegaAssignments.Add(new UserBodegaAssignment { UserId = userId, BodegaId = id });
        }
    }
}
