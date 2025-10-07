using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using Microsoft.AspNetCore.Authorization;

namespace CrmApp.Controllers;

[ApiController]
[Route("deals")]
[Authorize]
public class DealsController : ControllerBase
{
    private readonly CrmService _crmService;
    public DealsController(CrmService crmService) => _crmService = crmService;

    [HttpGet]
    public async Task<ActionResult> Get([FromQuery] string? owner_id, [FromQuery] string? stage)
    {
        DealStage? dealStage = null;
        if (!string.IsNullOrEmpty(stage))
        {
            if (!Enum.TryParse<DealStage>(stage.Replace(" ", ""), true, out var parsedStage))
            {
                return BadRequest(new { error = "Invalid deal stage", validStages = Enum.GetNames<DealStage>() });
            }
            dealStage = parsedStage;
        }
        
        return Ok(new { deals = await _crmService.GetAllDealsAsync(owner_id, dealStage) });
    }

    [HttpGet("{id}")]
    public async Task<ActionResult> Get(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid deal ID" });
        var deal = await _crmService.GetDealByIdAsync(id);
        if (deal is null) return NotFound(new { error = "Deal not found" });
        return Ok(new { deal });
    }
    
    [HttpPost]
    public async Task<IActionResult> Post(CreateDealRequest request)
    {
        if (!ObjectId.TryParse(request.Owner_id, out _)) 
            return BadRequest(new { error = "Invalid owner ID" });
        if (string.IsNullOrEmpty(request.Title))
            return BadRequest(new { error = "Owner ID and Title are required" });

        // Validate stage
        var dealStage = DealStage.LeadIdentified;
        if (!string.IsNullOrEmpty(request.Stage))
        {
            if (!Enum.TryParse<DealStage>(request.Stage.Replace(" ", ""), true, out dealStage))
            {
                return BadRequest(new { error = "Invalid deal stage", validStages = Enum.GetNames<DealStage>() });
            }
        }

        // Validate contacts if provided
        var contactIds = new List<string>();
        if (request.Contacts != null && request.Contacts.Any())
        {
            foreach (var contactId in request.Contacts)
            {
                if (!ObjectId.TryParse(contactId, out _))
                    return BadRequest(new { error = $"Invalid contact ID: {contactId}" });
                
                var contact = await _crmService.GetContactByIdAsync(contactId);
                if (contact == null)
                    return NotFound(new { error = $"Contact not found: {contactId}" });
            }
            contactIds = request.Contacts.ToList();
        }

        var deal = new Deal
        {
            OwnerId = request.Owner_id,
            Title = request.Title,
            Description = request.Description ?? "",
            DealAmount = request.Deal_amount ?? 0,
            Stage = dealStage,
            Probability = request.Probability ?? 0,
            ExpectedCloseDate = !string.IsNullOrEmpty(request.ExpectedCloseDate) ? DateTime.Parse(request.ExpectedCloseDate) : null,
            Contacts = contactIds
        };

        var newId = await _crmService.CreateDealAsync(deal);
        return CreatedAtAction(nameof(Get), new { id = newId }, new { message = "Deal created successfully", dealId = newId });
    }

    [HttpPost("batch")]
    public async Task<IActionResult> CreateMultiple(BatchDealRequest request)
    {
        if (request.Deals == null || !request.Deals.Any())
            return BadRequest(new { error = "Request body must contain a non-empty 'deals' array" });

        var results = await _crmService.CreateMultipleDealsAsync(request.Deals);
        
        if (results.Successful.Count == 0)
        {
            return BadRequest(new
            {
                message = "No deals were created",
                results
            });
        }
        else if (results.Failed.Count == 0)
        {
            return Created("", new
            {
                message = $"Successfully created {results.Successful.Count} deals",
                results
            });
        }
        else
        {
            return StatusCode(207, new
            {
                message = $"Created {results.Successful.Count} deals, failed to create {results.Failed.Count} deals",
                results
            });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateDealRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid deal ID" });
        
        var existingDeal = await _crmService.GetDealByIdAsync(id);
        if (existingDeal == null) return NotFound(new { error = "Deal not found" });

        // Update only provided fields
        if (request.Owner_id != null)
        {
            if (!ObjectId.TryParse(request.Owner_id, out _))
                return BadRequest(new { error = "Invalid owner ID" });
            existingDeal.OwnerId = request.Owner_id;
        }
        if (request.Title != null) existingDeal.Title = request.Title;
        if (request.Description != null) existingDeal.Description = request.Description;
        if (request.Deal_amount.HasValue) existingDeal.DealAmount = request.Deal_amount.Value;
        if (request.Probability.HasValue) existingDeal.Probability = request.Probability.Value;
        
        if (!string.IsNullOrEmpty(request.Stage))
        {
            if (!Enum.TryParse<DealStage>(request.Stage.Replace(" ", ""), true, out var dealStage))
                return BadRequest(new { error = "Invalid deal stage", validStages = Enum.GetNames<DealStage>() });
            existingDeal.Stage = dealStage;
        }

        if (!string.IsNullOrEmpty(request.ExpectedCloseDate))
            existingDeal.ExpectedCloseDate = DateTime.Parse(request.ExpectedCloseDate);
        
        if (!string.IsNullOrEmpty(request.ActualCloseDate))
            existingDeal.ActualCloseDate = DateTime.Parse(request.ActualCloseDate);

        if (request.Contacts != null)
        {
            foreach (var contactId in request.Contacts)
            {
                if (!ObjectId.TryParse(contactId, out _))
                    return BadRequest(new { error = $"Invalid contact ID: {contactId}" });
                
                var contact = await _crmService.GetContactByIdAsync(contactId);
                if (contact == null)
                    return NotFound(new { error = $"Contact not found: {contactId}" });
            }
            existingDeal.Contacts = request.Contacts.ToList();
        }

        var success = await _crmService.UpdateDealAsync(id, existingDeal);
        if (!success) return NotFound(new { error = "Deal not found" });
        return Ok(new { message = "Deal updated successfully" });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid deal ID" });
        var success = await _crmService.DeleteDealAsync(id);
        if (!success) return NotFound(new { error = "Deal not found" });
        return Ok(new { message = "Deal deleted successfully" });
    }
    
    [HttpPost("{id}/contacts")]
    public async Task<IActionResult> AddContacts(string id, [FromBody] ContactsRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid deal ID" });
        
        if (request.Contacts == null || !request.Contacts.Any())
            return BadRequest(new { error = "Contacts array is required and cannot be empty" });

        // Validate contacts exist
        foreach (var contactId in request.Contacts)
        {
            if (!ObjectId.TryParse(contactId, out _))
                return BadRequest(new { error = $"Invalid contact ID: {contactId}" });
            
            var contact = await _crmService.GetContactByIdAsync(contactId);
            if (contact == null)
                return NotFound(new { error = $"Contact not found: {contactId}" });
        }

        var success = await _crmService.AddContactsToDealAsync(id, request.Contacts);
        if (!success) return NotFound(new { error = "Deal not found" });
        return Ok(new { message = "Contacts added to deal successfully" });
    }

    [HttpDelete("{id}/contacts")]
    public async Task<IActionResult> RemoveContacts(string id, [FromBody] ContactsRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid deal ID" });
        
        if (request.Contacts == null || !request.Contacts.Any())
            return BadRequest(new { error = "Contacts array is required and cannot be empty" });

        var success = await _crmService.RemoveContactsFromDealAsync(id, request.Contacts);
        if (!success) return NotFound(new { error = "Deal not found" });
        return Ok(new { message = "Contacts removed from deal successfully" });
    }
}

public record CreateDealRequest(
    string Owner_id,
    string Title,
    string? Description,
    double? Deal_amount,
    string? Stage,
    double? Probability,
    string? ExpectedCloseDate,
    List<string>? Contacts
);

public record UpdateDealRequest(
    string? Owner_id,
    string? Title,
    string? Description,
    double? Deal_amount,
    string? Stage,
    double? Probability,
    string? ExpectedCloseDate,
    string? ActualCloseDate,
    List<string>? Contacts
);

public record BatchDealRequest(List<CreateDealRequest> Deals);

public record ContactsRequest(List<string> Contacts);

public record BatchDealResult(
    List<SuccessfulDeal> Successful,
    List<FailedDeal> Failed
);

public record SuccessfulDeal(string DealId, string Title);
public record FailedDeal(object Deal, string Reason);
