using CrmApp.Models;
using CrmApp.Services;
using Daemo.SDK;

namespace CrmApp.Functions;

public class CrmFunctions
{
    private readonly CrmService _crmService;

    public CrmFunctions(CrmService crmService)
    {
        _crmService = crmService;
    }

    // === ROLE: SalesRep ===
    // Functions for individual sales reps, scoped to their own data.
    // The `ownerId` is automatically injected from the agent context.

    [DaemoFunction("Lists the deals owned by the current user.", Category = "Deals", Roles = new[] { "SalesRep", "SalesManager" })]
    public async Task<List<Deal>> ListMyDeals(
        [FromDaemoContext("ownerId")] string ownerId,
        [ParameterDescription("Optional stage to filter deals by.")] DealStage? stage = null) 
        => await _crmService.GetAllDealsAsync(ownerId, stage);

    [DaemoFunction("Lists the contacts owned by the current user.", Category = "Contacts", Roles = new[] { "SalesRep", "SalesManager" })]
    public async Task<List<Contact>> ListMyContacts([FromDaemoContext("ownerId")] string ownerId) 
        => await _crmService.GetAllContactsAsync(ownerId);

    [DaemoFunction("Creates a new note for the current user, optionally linking it to a deal and contacts.", Category = "Notes", Roles = new[] { "SalesRep", "SalesManager" })]
    public async Task<string> CreateNote(
        [FromDaemoContext("ownerId")] string ownerId,
        [ParameterDescription("The title of the note.")] string title,
        [ParameterDescription("The main content of the note.")] string content,
        [ParameterDescription("Optional deal ID to associate this note with.")] string? dealId = null,
        [ParameterDescription("Optional list of contact IDs to associate with this note.")] List<string>? contactIds = null)
    {
        var newNote = new Note
        {
            OwnerId = ownerId,
            Title = title,
            NoteContent = content,
            DealId = dealId,
            ContactIds = contactIds ?? new List<string>(),
            MeetingDate = DateTime.UtcNow
        };
        return await _crmService.CreateNoteAsync(newNote);
    }
    
    [DaemoFunction("Performs a semantic search on the current user's notes.", Category = "Notes", Roles = new[] { "SalesRep", "SalesManager" })]
    public async Task<List<NoteSearchResult>> SearchMyNotes(
        [FromDaemoContext("ownerId")] string ownerId, 
        [ParameterDescription("The natural language search query.")] string searchQuery, 
        [ParameterDescription("Maximum number of results to return.")] int limit = 5) 
        => await _crmService.SearchNotesAsync(ownerId, searchQuery, limit);

    [DaemoFunction("Updates the stage of a deal owned by the current user.", Category = "Deals", Roles = new[] { "SalesRep", "SalesManager" })]
    public async Task<bool> UpdateMyDealStage(
        [FromDaemoContext("ownerId")] string ownerId, 
        [ParameterDescription("The ID of the deal to update.")] string dealId, 
        [ParameterDescription("The new stage for the deal.")] DealStage newStage)
    {
        // Security check: ensure the user owns the deal before updating
        var deal = await _crmService.GetDealByIdAsync(dealId);
        if (deal == null || deal.OwnerId != ownerId)
        {
            throw new UnauthorizedAccessException("You can only update deals that you own.");
        }
        return await _crmService.UpdateDealStageAsync(dealId, newStage);
    }
    
    // === ROLE: SalesManager ===
    // Functions for managers to get an overview of team performance.

    [DaemoFunction("Gets a summary of the entire deal pipeline, grouped by stage.", Category = "Reporting", Roles = new[] { "SalesManager", "Admin" })]
    public async Task<object> GetDealPipelineSummary()
    {
        var allDeals = await _crmService.GetAllDealsAsync();
        var summary = allDeals
            .GroupBy(d => d.Stage)
            .Select(g => new
            {
                Stage = g.Key.ToString(),
                Count = g.Count(),
                TotalValue = g.Sum(d => d.DealAmount)
            })
            .OrderBy(s => s.Stage);
        return summary;
    }
    
    [DaemoFunction("Finds deals across all sales reps, with optional filters.", Category = "Deals", Roles = new[] { "SalesManager", "Admin" })]
    public async Task<List<Deal>> FindAllDeals(
        [ParameterDescription("Optional user ID to filter deals by a specific sales rep.")] string? ownerId = null, 
        [ParameterDescription("Optional stage to filter deals by.")] DealStage? stage = null) 
        => await _crmService.GetAllDealsAsync(ownerId, stage);
        
    // [DaemoFunction("Identifies the top performing sales reps based on the value of 'Closed Won' deals.", Category = "Reporting", Roles = new[] { "SalesManager", "Admin" })]
    // public async Task<object> GetTopPerformingReps([ParameterDescription("The number of top reps to return.")] int limit = 3)
    // {
    //     var deals = await _crmService.GetAllDealsAsync(stage: DealStage.ClosedWon);
    //     var users = await _crmService.GetAllUsersAsync();
    //     var userMap = users.ToDictionary(u => u.Id, u => u.Name);
    //
    //     var repPerformance = deals
    //         .GroupBy(d => d.OwnerId)
    //         .Select(g => new
    //         {
    //             OwnerId = g.Key,
    //             OwnerName = userMap.GetValueOrDefault(g.Key, "Unknown User"),
    //             TotalValue = g.Sum(d => d.DealAmount),
    //             DealsWon = g.Count()
    //         })
    //         .OrderByDescending(r => r.TotalValue)
    //         .Take(limit);
    //         
    //     return repPerformance;
    // }

    [DaemoFunction("Reassigns a deal from one user to another.", Category = "Deals", Roles = new[] { "SalesManager", "Admin" })]
    public async Task<bool> ReassignDeal(
        [ParameterDescription("The ID of the deal to reassign.")] string dealId, 
        [ParameterDescription("The ID of the new owner.")] string newOwnerId)
    {
        var deal = await _crmService.GetDealByIdAsync(dealId);
        if (deal == null) throw new KeyNotFoundException("Deal not found.");
        
        var newOwner = await _crmService.GetUserByIdAsync(newOwnerId);
        if (newOwner == null) throw new KeyNotFoundException("New owner not found.");
        
        deal.OwnerId = newOwnerId;
        return await _crmService.UpdateDealAsync(dealId, deal);
    }
    
    // === ROLE: Admin ===
    // High-privilege, potentially destructive functions.

    [DaemoFunction("Lists all users in the system.", Category = "Users", Roles = new[] { "Admin" })]
    public async Task<List<User>> ListAllUsers() => await _crmService.GetAllUsersAsync();
    
    [DaemoFunction("Permanently deletes a contact and all associated notes from the system. This action is irreversible.", Category = "Contacts", Roles = new[] { "Admin" })]
    public async Task<object> PermanentlyDeleteContact([ParameterDescription("The ID of the contact to delete.")] string contactId)
    {
        var notes = await _crmService.GetNotesAsync(null, null, contactId);
        int notesDeleted = 0;
        foreach (var note in notes)
        {
            await _crmService.DeleteNoteAsync(note.Id);
            notesDeleted++;
        }
        
        bool contactDeleted = await _crmService.DeleteContactAsync(contactId);

        if (!contactDeleted)
        {
            return new { success = false, message = "Contact not found or could not be deleted." };
        }
        
        return new { success = true, message = $"Contact and {notesDeleted} associated notes were permanently deleted." };
    }

    [DaemoFunction("Permanently deletes a user and reassigns their contacts and deals to another user.", Category = "Users", Roles = new[] { "Admin" })]
    public async Task<object> DeleteUserAndReassignData(
        [ParameterDescription("The ID of the user to delete.")] string userIdToDelete, 
        [ParameterDescription("The ID of the user to receive the data.")] string reassignToUserId)
    {
        var contacts = await _crmService.GetAllContactsAsync(userIdToDelete);
        foreach (var contact in contacts)
        {
            contact.OwnerId = reassignToUserId;
            await _crmService.UpdateContactAsync(contact.Id, contact);
        }
        
        var deals = await _crmService.GetAllDealsAsync(userIdToDelete);
        foreach (var deal in deals)
        {
            deal.OwnerId = reassignToUserId;
            await _crmService.UpdateDealAsync(deal.Id, deal);
        }

        await _crmService.DeleteUserAsync(userIdToDelete);
        
        return new { success = true, message = $"User {userIdToDelete} deleted. Reassigned {contacts.Count} contacts and {deals.Count} deals to user {reassignToUserId}." };
    }
}
