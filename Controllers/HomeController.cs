using Microsoft.AspNetCore.Mvc;

namespace PedidosBodegasNetFull.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            if (User.IsInRole("admin") || User.IsInRole("supervisor") || User.IsInRole("comprador"))
                return RedirectToAction("Index", "Admin");

            return RedirectToAction("Index", "Bodega");
        }

        return View();
    }


    public IActionResult Error()
    {
        ViewData["Title"] = "Error";
        return View();
    }
}
