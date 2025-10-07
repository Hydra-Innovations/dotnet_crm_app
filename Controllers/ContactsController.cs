using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using Microsoft.AspNetCore.Authorization;

namespace CrmApp.Controllers;

[ApiController]
[Route("contacts")]
[Authorize]
public class ContactsController : ControllerBase
{
    private readonly CrmService _crmService;
    public ContactsController(CrmService crmService) => _crmService = crmService;

    [HttpGet]
    public async Task<ActionResult> Get([FromQuery] string? owner_id) =>
        Ok(new { contacts = await _crmService.GetAllContactsAsync(owner_id) });

    [HttpGet("{id}")]
    public async Task<ActionResult> GetById(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid contact ID" });
        var contact = await _crmService.GetContactByIdAsync(id);
        if (contact is null) return NotFound(new { error = "Contact not found" });
        return Ok(new { contact });
    }
    
    [HttpPost]
    public async Task<IActionResult> Post(CreateContactRequest request)
    {
        // Validate required fields
        if (!ObjectId.TryParse(request.Owner_id, out _)) 
            return BadRequest(new { error = "Invalid owner ID" });
        if (string.IsNullOrEmpty(request.FirstName) || string.IsNullOrEmpty(request.LastName) || string.IsNullOrEmpty(request.Email))
            return BadRequest(new { error = "Owner ID, First Name, Last Name, and Email are required" });

        var contact = new Contact
        {
            OwnerId = request.Owner_id,
            FirstName = request.FirstName,
            LastName = request.LastName,
            Email = request.Email,
            Phone = request.Phone ?? "",
            Company = request.Company ?? "",
            JobTitle = request.JobTitle ?? ""
        };

        var (newId, error) = await _crmService.CreateContactAsync(contact);
        if (error != null) return BadRequest(new { error });
        
        return CreatedAtAction(nameof(GetById), new { id = newId }, new { message = "Contact created successfully", contactId = newId });
    }

    [HttpPost("batch")]
    public async Task<IActionResult> CreateMultiple(BatchContactRequest request)
    {
        if (request.Contacts == null || !request.Contacts.Any())
            return BadRequest(new { error = "Request body must contain a non-empty 'contacts' array" });

        var results = await _crmService.CreateMultipleContactsAsync(request.Contacts);
        
        if (results.Successful.Count == 0)
        {
            return BadRequest(new
            {
                message = "No contacts were created",
                results
            });
        }
        else if (results.Failed.Count == 0)
        {
            return Created("", new
            {
                message = $"Successfully created {results.Successful.Count} contacts",
                results
            });
        }
        else
        {
            return StatusCode(207, new
            {
                message = $"Created {results.Successful.Count} contacts, failed to create {results.Failed.Count} contacts",
                results
            });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateContactRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid contact ID" });
        
        var existingContact = await _crmService.GetContactByIdAsync(id);
        if (existingContact == null) return NotFound(new { error = "Contact not found" });

        // Update only provided fields
        if (request.FirstName != null) existingContact.FirstName = request.FirstName;
        if (request.LastName != null) existingContact.LastName = request.LastName;
        if (request.Email != null) existingContact.Email = request.Email;
        if (request.Phone != null) existingContact.Phone = request.Phone;
        if (request.Company != null) existingContact.Company = request.Company;
        if (request.JobTitle != null) existingContact.JobTitle = request.JobTitle;

        var (success, error) = await _crmService.UpdateContactAsync(id, existingContact);
        if (!success && error != null) return BadRequest(new { error });
        if (!success) return NotFound(new { error = "Contact not found" });
        return Ok(new { message = "Contact updated successfully" });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid contact ID" });
        try
        {
            var success = await _crmService.DeleteContactAsync(id);
            if (!success) return NotFound(new { error = "Contact not found" });
            return Ok(new { message = "Contact deleted successfully" });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}

public record CreateContactRequest(
    string Owner_id,
    string FirstName,
    string LastName,
    string Email,
    string? Phone,
    string? Company,
    string? JobTitle
);

public record UpdateContactRequest(
    string? FirstName,
    string? LastName,
    string? Email,
    string? Phone,
    string? Company,
    string? JobTitle
);

public record BatchContactRequest(List<CreateContactRequest> Contacts);

public record BatchContactResult(
    List<SuccessfulContact> Successful,
    List<FailedContact> Failed
);

public record SuccessfulContact(string ContactId, string Email);
public record FailedContact(object Contact, string Reason);
