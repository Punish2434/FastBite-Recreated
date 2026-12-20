using FastBite.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using System.Text.RegularExpressions;

namespace FastBite.Areas.Customer.Controllers;

[Area("Customer")]
public class DeliveryController(ILogger<DeliveryController> logger, CosmosClient? client = null) : Controller
{
    [HttpGet("/delivery")]
    public async Task<IActionResult> Index(string? pin, CancellationToken cancellationToken)
    {
        if (!Request.Query.ContainsKey("pin")) return View();
        if (pin is null || !Regex.IsMatch(pin, @"\A[1-9][0-9]{5}\z"))
        {
            ViewBag.Message = "Enter a six-digit Indian PIN starting with 1–9.";
            return View();
        }

        ViewBag.Pin = pin;
        if (client != null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var zone = await DeliveryZones.ReadAsync(client, pin, timeout.Token);
                if (zone == null) ViewBag.Message = "No demo coverage information for this PIN.";
                return View(zone);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Delivery lookup failed: {Type}, status {Status}, activity {Activity}",
                    ex.GetType().Name, (ex as CosmosException)?.StatusCode, (ex as CosmosException)?.ActivityId);
            }
        }
        Response.StatusCode = 503;
        ViewBag.Message = "Coverage check temporarily unavailable. Please try again later.";
        return View();
    }
}
