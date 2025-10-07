using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using Microsoft.AspNetCore.Authorization;

namespace CrmApp.Controllers;

[ApiController]
[Route("notes")]
[Authorize]
public class NotesController : ControllerBase
{
    private readonly CrmService _crmService;
    public NotesController(CrmService crmService) => _crmService = crmService;

    [HttpGet]
    public async Task<ActionResult> Get([FromQuery] string? owner_id, [FromQuery] string? deal, [FromQuery] string? contact) =>
        Ok(new { notes = await _crmService.GetNotesAsync(owner_id, deal, contact) });

    [HttpGet("{id}")]
    public async Task<ActionResult> Get(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid note ID" });
        var note = await _crmService.GetNoteByIdAsync(id);
        if (note is null) return NotFound(new { error = "Note not found" });
        return Ok(new { note });
    }

    [HttpGet("deal/{dealId}")]
    public async Task<ActionResult> GetByDeal(string dealId)
    {
        if (!ObjectId.TryParse(dealId, out _)) return BadRequest(new { error = "Invalid deal ID" });
        return Ok(new { notes = await _crmService.GetNotesAsync(null, dealId, null) });
    }

    [HttpGet("contact/{contactId}")]
    public async Task<ActionResult> GetByContact(string contactId)
    {
        if (!ObjectId.TryParse(contactId, out _)) return BadRequest(new { error = "Invalid contact ID" });
        return Ok(new { notes = await _crmService.GetNotesAsync(null, null, contactId) });
    }

    [HttpGet("search")]
    public async Task<IActionResult> SearchNotes([FromQuery] string owner_id, [FromQuery] string query, [FromQuery] int limit = 10)
    {
        if (!ObjectId.TryParse(owner_id, out _)) return BadRequest(new { error = "Invalid owner ID" });
        if (string.IsNullOrEmpty(query)) return BadRequest(new { error = "Search query is required" });
        
        var notes = await _crmService.SearchNotesAsync(owner_id, query, limit);
        return Ok(new { notes });
    }

    [HttpPost]
    public async Task<IActionResult> Post(CreateNoteRequest request)
    {
        if (!ObjectId.TryParse(request.Owner_id, out _))
            return BadRequest(new { error = "Invalid owner ID" });
        if (string.IsNullOrEmpty(request.Title) || string.IsNullOrEmpty(request.NoteContent))
            return BadRequest(new { error = "Owner ID, title, and note content are required" });

        // Validate deal if provided
        if (!string.IsNullOrEmpty(request.Deal) && !ObjectId.TryParse(request.Deal, out _))
            return BadRequest(new { error = "Invalid deal ID" });

        // Validate contacts if provided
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
        }

        var note = new Note
        {
            OwnerId = request.Owner_id,
            DealId = request.Deal,
            ContactIds = request.Contacts ?? new List<string>(),
            MeetingDate = !string.IsNullOrEmpty(request.MeetingDate) ? DateTime.Parse(request.MeetingDate) : DateTime.UtcNow,
            Title = request.Title,
            NoteContent = request.NoteContent
        };

        var newId = await _crmService.CreateNoteAsync(note);
        return CreatedAtAction(nameof(Get), new { id = newId }, new { message = "Note created successfully", noteId = newId });
    }

    [HttpPost("batch")]
    public async Task<IActionResult> CreateMultiple(BatchNoteRequest request)
    {
        if (request.Notes == null || !request.Notes.Any())
            return BadRequest(new { error = "Request body must contain a non-empty 'notes' array" });

        var results = await _crmService.CreateMultipleNotesAsync(request.Notes);
        
        if (results.Successful.Count == 0)
        {
            return BadRequest(new
            {
                message = "No notes were created",
                results
            });
        }
        else if (results.Failed.Count == 0)
        {
            return Created("", new
            {
                message = $"Successfully created {results.Successful.Count} notes",
                results
            });
        }
        else
        {
            return StatusCode(207, new
            {
                message = $"Created {results.Successful.Count} notes, failed to create {results.Failed.Count} notes",
                results
            });
        }
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateNoteRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid note ID" });
        
        var existingNote = await _crmService.GetNoteByIdAsync(id);
        if (existingNote == null) return NotFound(new { error = "Note not found" });

        // Update only provided fields
        if (request.Title != null) existingNote.Title = request.Title;
        if (request.NoteContent != null) existingNote.NoteContent = request.NoteContent;
        if (request.Deal != null)
        {
            if (!ObjectId.TryParse(request.Deal, out _))
                return BadRequest(new { error = "Invalid deal ID" });
            existingNote.DealId = request.Deal;
        }
        if (!string.IsNullOrEmpty(request.MeetingDate))
        {
            if (!DateTime.TryParse(request.MeetingDate, out var meetingDate))
                return BadRequest(new { error = "Invalid meeting date format" });
            existingNote.MeetingDate = meetingDate;
        }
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
            existingNote.ContactIds = request.Contacts;
        }

        var success = await _crmService.UpdateNoteAsync(id, existingNote);
        if (!success) return NotFound(new { error = "Note not found" });
        return Ok(new { message = "Note updated successfully" });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid note ID" });
        var success = await _crmService.DeleteNoteAsync(id);
        if (!success) return NotFound(new { error = "Note not found" });
        return Ok(new { message = "Note deleted successfully" });
    }
}

public record CreateNoteRequest(
    string Owner_id,
    string? Deal,
    List<string>? Contacts,
    string? MeetingDate,
    string Title,
    string NoteContent
);

public record UpdateNoteRequest(
    string? Title,
    string? NoteContent,
    string? Deal,
    List<string>? Contacts,
    string? MeetingDate
);

public record BatchNoteRequest(List<CreateNoteRequest> Notes);

public record BatchNoteResult(
    List<SuccessfulNote> Successful,
    List<FailedNote> Failed
);

public record SuccessfulNote(string NoteId, string Title);
public record FailedNote(object Note, string Reason);
