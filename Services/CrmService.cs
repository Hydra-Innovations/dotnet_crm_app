using MongoDB.Driver;
using CrmApp.Models;
using MongoDB.Bson;
using System.Text;
using System.Text.Json;
using System.Net.Http.Headers;
using CrmApp.Controllers;

namespace CrmApp.Services;

public class CrmService
{
    private readonly IMongoCollection<User> _users;
    private readonly IMongoCollection<Contact> _contacts;
    private readonly IMongoCollection<Deal> _deals;
    private readonly IMongoCollection<Note> _notes;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpClientFactory;

    public CrmService(IConfiguration config, IHttpClientFactory httpClientFactory)
    {
        _config = config;
        _httpClientFactory = httpClientFactory;
        var connectionString = config["MONGODB_URI"] ?? throw new InvalidOperationException("MONGODB_URI not configured");
        var databaseName = config["MONGODB_DB_NAME"] ?? "daemo_crm";

        var client = new MongoClient(connectionString);
        var database = client.GetDatabase(databaseName);

        _users = database.GetCollection<User>("users");
        _contacts = database.GetCollection<Contact>("contacts");
        _deals = database.GetCollection<Deal>("deals");
        _notes = database.GetCollection<Note>("notes");
    }

    // --- User Methods ---
    public async Task<List<User>> GetAllUsersAsync() => await _users.Find(_ => true).ToListAsync();
    public async Task<User?> GetUserByIdAsync(string id) => await _users.Find(u => u.Id == id).FirstOrDefaultAsync();
    public async Task<string> CreateUserAsync(User user)
    {
        await _users.InsertOneAsync(user);
        return user.Id;
    }
    public async Task<bool> UpdateUserAsync(string id, User userIn)
    {
        userIn.Id = id; // Ensure ID matches
        var result = await _users.ReplaceOneAsync(u => u.Id == id, userIn);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }
    public async Task<bool> DeleteUserAsync(string id)
    {
        var result = await _users.DeleteOneAsync(u => u.Id == id);
        return result.IsAcknowledged && result.DeletedCount > 0;
    }

    // --- Contact Methods ---
    public async Task<List<Contact>> GetAllContactsAsync(string? ownerId = null)
    {
        var filter = ownerId != null ? Builders<Contact>.Filter.Eq(c => c.OwnerId, ownerId) : Builders<Contact>.Filter.Empty;
        return await _contacts.Find(filter).ToListAsync();
    }
    public async Task<Contact?> GetContactByIdAsync(string id) => await _contacts.Find(c => c.Id == id).FirstOrDefaultAsync();
    public async Task<(string? id, string? error)> CreateContactAsync(Contact contact)
    {
        var existing = await _contacts.Find(c => c.Email == contact.Email).FirstOrDefaultAsync();
        if (existing != null) return (null, "Contact with this email already exists");

        contact.CreatedAt = DateTime.UtcNow;
        contact.UpdatedAt = DateTime.UtcNow;
        await _contacts.InsertOneAsync(contact);
        return (contact.Id, null);
    }
    public async Task<(bool success, string? error)> UpdateContactAsync(string id, Contact contactIn)
    {
        var existingWithEmail = await _contacts.Find(c => c.Email == contactIn.Email && c.Id != id).FirstOrDefaultAsync();
        if (existingWithEmail != null) return (false, "Contact with this email already exists");
        
        contactIn.Id = id; // Ensure ID matches
        contactIn.UpdatedAt = DateTime.UtcNow;
        var result = await _contacts.ReplaceOneAsync(c => c.Id == id, contactIn);
        return (result.IsAcknowledged && result.ModifiedCount > 0, null);
    }
    public async Task<bool> DeleteContactAsync(string id)
    {
        var associatedDeal = await _deals.Find(d => d.Contacts.Contains(id)).FirstOrDefaultAsync();
        if (associatedDeal != null)
        {
            throw new InvalidOperationException("Cannot delete contact as it is associated with one or more deals");
        }
        var result = await _contacts.DeleteOneAsync(c => c.Id == id);
        return result.DeletedCount > 0;
    }

    // --- Batch Contact Methods ---
    public async Task<BatchContactResult> CreateMultipleContactsAsync(List<CreateContactRequest> contactsData)
    {
        var results = new BatchContactResult(new List<SuccessfulContact>(), new List<FailedContact>());
        
        // Extract emails for duplicate checking
        var emails = contactsData.Select(c => c.Email).Where(e => !string.IsNullOrEmpty(e)).ToList();
        var duplicateEmails = emails.GroupBy(e => e).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        
        if (duplicateEmails.Any())
        {
            foreach (var contact in contactsData)
            {
                results.Failed.Add(new FailedContact(contact, "Duplicate emails found within batch"));
            }
            return results;
        }

        // Check existing emails in database
        var existingEmails = await _contacts
            .Find(Builders<Contact>.Filter.In(c => c.Email, emails))
            .Project(c => c.Email)
            .ToListAsync();
        var existingEmailSet = new HashSet<string>(existingEmails);

        foreach (var contactData in contactsData)
        {
            if (string.IsNullOrEmpty(contactData.Owner_id) || string.IsNullOrEmpty(contactData.FirstName) || 
                string.IsNullOrEmpty(contactData.LastName) || string.IsNullOrEmpty(contactData.Email))
            {
                results.Failed.Add(new FailedContact(contactData, "Missing required fields (owner_id, firstName, lastName, or email)"));
                continue;
            }

            if (!ObjectId.TryParse(contactData.Owner_id, out _))
            {
                results.Failed.Add(new FailedContact(contactData, "Invalid owner ID"));
                continue;
            }

            if (existingEmailSet.Contains(contactData.Email))
            {
                results.Failed.Add(new FailedContact(contactData, "Email already exists"));
                continue;
            }

            try
            {
                var contact = new Contact
                {
                    OwnerId = contactData.Owner_id,
                    FirstName = contactData.FirstName,
                    LastName = contactData.LastName,
                    Email = contactData.Email,
                    Phone = contactData.Phone ?? "",
                    Company = contactData.Company ?? "",
                    JobTitle = contactData.JobTitle ?? "",
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _contacts.InsertOneAsync(contact);
                results.Successful.Add(new SuccessfulContact(contact.Id, contactData.Email));
                existingEmailSet.Add(contactData.Email);
            }
            catch (Exception ex)
            {
                results.Failed.Add(new FailedContact(contactData, $"Database error: {ex.Message}"));
            }
        }

        return results;
    }

    // --- Deal Methods ---
    public async Task<List<Deal>> GetAllDealsAsync(string? ownerId = null, DealStage? stage = null)
    {
        var filterBuilder = Builders<Deal>.Filter;
        var filter = filterBuilder.Empty;
        if (ownerId != null) filter &= filterBuilder.Eq(d => d.OwnerId, ownerId);
        if (stage != null) filter &= filterBuilder.Eq(d => d.Stage, stage);
        return await _deals.Find(filter).ToListAsync();
    }
    public async Task<Deal?> GetDealByIdAsync(string id) => await _deals.Find(d => d.Id == id).FirstOrDefaultAsync();
    public async Task<string> CreateDealAsync(Deal deal)
    {
        deal.CreatedAt = DateTime.UtcNow;
        deal.UpdatedAt = DateTime.UtcNow;
        await _deals.InsertOneAsync(deal);
        return deal.Id;
    }
    public async Task<bool> UpdateDealAsync(string id, Deal dealIn)
    {
        dealIn.Id = id; // Ensure ID matches
        dealIn.UpdatedAt = DateTime.UtcNow;
        var result = await _deals.ReplaceOneAsync(d => d.Id == id, dealIn);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }
    public async Task<bool> DeleteDealAsync(string id)
    {
        var result = await _deals.DeleteOneAsync(d => d.Id == id);
        return result.IsAcknowledged && result.DeletedCount > 0;
    }
    public async Task<bool> UpdateDealStageAsync(string id, DealStage newStage)
    {
        var update = Builders<Deal>.Update
            .Set(d => d.Stage, newStage)
            .Set(d => d.UpdatedAt, DateTime.UtcNow);

        if (newStage == DealStage.ClosedWon || newStage == DealStage.ClosedLost)
        {
            update = update.Set(d => d.ActualCloseDate, DateTime.UtcNow);
        }

        var result = await _deals.UpdateOneAsync(d => d.Id == id, update);
        return result.ModifiedCount > 0;
    }
    public async Task<bool> AddContactsToDealAsync(string dealId, List<string> contactIds)
    {
        var update = Builders<Deal>.Update
            .AddToSetEach(d => d.Contacts, contactIds)
            .Set(d => d.UpdatedAt, DateTime.UtcNow);
        var result = await _deals.UpdateOneAsync(d => d.Id == dealId, update);
        return result.ModifiedCount > 0;
    }
    public async Task<bool> RemoveContactsFromDealAsync(string dealId, List<string> contactIds)
    {
        var update = Builders<Deal>.Update
            .PullAll(d => d.Contacts, contactIds)
            .Set(d => d.UpdatedAt, DateTime.UtcNow);
        var result = await _deals.UpdateOneAsync(d => d.Id == dealId, update);
        return result.ModifiedCount > 0;
    }

    // --- Batch Deal Methods ---
    public async Task<BatchDealResult> CreateMultipleDealsAsync(List<CreateDealRequest> dealsData)
    {
        var results = new BatchDealResult(new List<SuccessfulDeal>(), new List<FailedDeal>());

        foreach (var dealData in dealsData)
        {
            if (string.IsNullOrEmpty(dealData.Owner_id) || string.IsNullOrEmpty(dealData.Title))
            {
                results.Failed.Add(new FailedDeal(dealData, "Missing required fields (owner_id or title)"));
                continue;
            }

            if (!ObjectId.TryParse(dealData.Owner_id, out _))
            {
                results.Failed.Add(new FailedDeal(dealData, "Invalid owner ID"));
                continue;
            }

            // Validate stage
            var dealStage = DealStage.LeadIdentified;
            if (!string.IsNullOrEmpty(dealData.Stage))
            {
                if (!Enum.TryParse<DealStage>(dealData.Stage.Replace(" ", ""), true, out dealStage))
                {
                    results.Failed.Add(new FailedDeal(dealData, $"Invalid deal stage. Valid stages: {string.Join(", ", Enum.GetNames<DealStage>())}"));
                    continue;
                }
            }

            // Validate contacts if provided
            var contactIds = new List<string>();
            if (dealData.Contacts != null && dealData.Contacts.Any())
            {
                bool contactsValid = true;
                foreach (var contactId in dealData.Contacts)
                {
                    if (!ObjectId.TryParse(contactId, out _))
                    {
                        results.Failed.Add(new FailedDeal(dealData, $"Invalid contact ID: {contactId}"));
                        contactsValid = false;
                        break;
                    }
                    var contact = await GetContactByIdAsync(contactId);
                    if (contact == null)
                    {
                        results.Failed.Add(new FailedDeal(dealData, $"Contact not found: {contactId}"));
                        contactsValid = false;
                        break;
                    }
                }
                if (!contactsValid) continue;
                contactIds = dealData.Contacts.ToList();
            }

            try
            {
                var deal = new Deal
                {
                    OwnerId = dealData.Owner_id,
                    Title = dealData.Title,
                    Description = dealData.Description ?? "",
                    DealAmount = dealData.Deal_amount ?? 0,
                    Stage = dealStage,
                    Probability = dealData.Probability ?? 0,
                    ExpectedCloseDate = !string.IsNullOrEmpty(dealData.ExpectedCloseDate) ? DateTime.Parse(dealData.ExpectedCloseDate) : null,
                    Contacts = contactIds,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _deals.InsertOneAsync(deal);
                results.Successful.Add(new SuccessfulDeal(deal.Id, dealData.Title));
            }
            catch (Exception ex)
            {
                results.Failed.Add(new FailedDeal(dealData, $"Database error: {ex.Message}"));
            }
        }

        return results;
    }

    // --- Note Methods ---
    public async Task<List<Note>> GetNotesAsync(string? ownerId, string? dealId, string? contactId)
    {
        var filterBuilder = Builders<Note>.Filter;
        var filter = filterBuilder.Empty;
        var projection = Builders<Note>.Projection.Exclude(n => n.ContentVector);

        if (ownerId != null && ObjectId.TryParse(ownerId, out _))
        {
            filter &= filterBuilder.Eq(n => n.OwnerId, ownerId);
        }
        if (dealId != null && ObjectId.TryParse(dealId, out _))
        {
            filter &= filterBuilder.Eq(n => n.DealId, dealId);
        }
        if (contactId != null && ObjectId.TryParse(contactId, out _))
        {
            filter &= filterBuilder.AnyEq(n => n.ContactIds, contactId);
        }

        return await _notes.Find(filter).Project<Note>(projection).SortByDescending(n => n.MeetingDate).ToListAsync();
    }
    public async Task<Note?> GetNoteByIdAsync(string id) => await _notes.Find(n => n.Id == id).Project<Note>(Builders<Note>.Projection.Exclude(n => n.ContentVector)).FirstOrDefaultAsync();
    public async Task<string> CreateNoteAsync(Note note)
    {
        note.ContentVector = await GenerateEmbeddingAsync(note.NoteContent);
        note.CreatedAt = DateTime.UtcNow;
        note.UpdatedAt = DateTime.UtcNow;
        await _notes.InsertOneAsync(note);
        return note.Id;
    }
    public async Task<bool> UpdateNoteAsync(string id, Note noteIn)
    {
        var existingNote = await _notes.Find(n => n.Id == id).FirstOrDefaultAsync();
        if (existingNote == null) return false;

        // If content changes, regenerate vector
        if (existingNote.NoteContent != noteIn.NoteContent)
        {
            noteIn.ContentVector = await GenerateEmbeddingAsync(noteIn.NoteContent);
        } 
        else
        {
            noteIn.ContentVector = existingNote.ContentVector; // Preserve existing vector
        }

        noteIn.Id = id; // Ensure ID matches
        noteIn.UpdatedAt = DateTime.UtcNow;
        var result = await _notes.ReplaceOneAsync(n => n.Id == id, noteIn);
        return result.IsAcknowledged && result.ModifiedCount > 0;
    }
    public async Task<bool> DeleteNoteAsync(string id)
    {
        var result = await _notes.DeleteOneAsync(n => n.Id == id);
        return result.IsAcknowledged && result.DeletedCount > 0;
    }

    public async Task<List<NoteSearchResult>> SearchNotesAsync(string ownerId, string query, int limit = 10)
    {
        var queryVector = await GenerateEmbeddingAsync(query);

        var pipeline = new BsonDocument[]
        {
            new BsonDocument("$vectorSearch", new BsonDocument
            {
                { "index", "notes_vector_index" },
                { "path", "contentVector" },
                { "queryVector", new BsonArray(queryVector) },
                { "numCandidates", 100 },
                { "limit", limit }
            }),
            new BsonDocument("$match", new BsonDocument("owner_id", new ObjectId(ownerId))),
            new BsonDocument("$project", new BsonDocument
            {
                { "_id", 1 }, { "owner_id", 1 }, { "deal", 1 }, { "contacts", 1 },
                { "meetingDate", 1 }, { "title", 1 }, { "noteContent", 1 },
                { "createdAt", 1 }, { "updatedAt", 1 },
                { "score", new BsonDocument("$meta", "searchScore") }
            })
        };

        var results = await _notes.Aggregate<NoteSearchResult>(pipeline).ToListAsync();
        return results;
    }

    // --- Batch Note Methods ---
    public async Task<BatchNoteResult> CreateMultipleNotesAsync(List<CreateNoteRequest> notesData)
    {
        var results = new BatchNoteResult(new List<SuccessfulNote>(), new List<FailedNote>());

        foreach (var noteData in notesData)
        {
            if (string.IsNullOrEmpty(noteData.Owner_id) || string.IsNullOrEmpty(noteData.Title) || string.IsNullOrEmpty(noteData.NoteContent))
            {
                results.Failed.Add(new FailedNote(noteData, "Missing required fields (owner_id, title, or noteContent)"));
                continue;
            }

            if (!ObjectId.TryParse(noteData.Owner_id, out _))
            {
                results.Failed.Add(new FailedNote(noteData, "Invalid owner ID"));
                continue;
            }

            // Validate deal if provided
            if (!string.IsNullOrEmpty(noteData.Deal) && !ObjectId.TryParse(noteData.Deal, out _))
            {
                results.Failed.Add(new FailedNote(noteData, "Invalid deal ID"));
                continue;
            }

            // Validate contacts if provided
            if (noteData.Contacts != null)
            {
                bool contactsValid = true;
                foreach (var contactId in noteData.Contacts)
                {
                    if (!ObjectId.TryParse(contactId, out _))
                    {
                        results.Failed.Add(new FailedNote(noteData, $"Invalid contact ID: {contactId}"));
                        contactsValid = false;
                        break;
                    }
                    var contact = await GetContactByIdAsync(contactId);
                    if (contact == null)
                    {
                        results.Failed.Add(new FailedNote(noteData, $"Contact not found: {contactId}"));
                        contactsValid = false;
                        break;
                    }
                }
                if (!contactsValid) continue;
            }

            try
            {
                var note = new Note
                {
                    OwnerId = noteData.Owner_id,
                    DealId = noteData.Deal,
                    ContactIds = noteData.Contacts ?? new List<string>(),
                    MeetingDate = !string.IsNullOrEmpty(noteData.MeetingDate) ? DateTime.Parse(noteData.MeetingDate) : DateTime.UtcNow,
                    Title = noteData.Title,
                    NoteContent = noteData.NoteContent,
                    ContentVector = await GenerateEmbeddingAsync(noteData.NoteContent),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _notes.InsertOneAsync(note);
                results.Successful.Add(new SuccessfulNote(note.Id, noteData.Title));
            }
            catch (Exception ex)
            {
                results.Failed.Add(new FailedNote(noteData, $"Database error or embedding generation failed: {ex.Message}"));
            }
        }

        return results;
    }
    
    // --- Embedding Helper ---
    private async Task<List<double>> GenerateEmbeddingAsync(string text)
    {
        var apiKey = _config["OPENAI_API_KEY"];
        if (string.IsNullOrEmpty(apiKey))
        {
            Console.WriteLine("[CrmService] WARNING: OPENAI_API_KEY not found. Returning dummy vector for embedding.");
            // Return a dummy vector of the correct dimension (1536 for text-embedding-ada-002)
            return Enumerable.Repeat(0.0, 1536).ToList();
        }

        var client = _httpClientFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var requestBody = new
        {
            input = text,
            model = "text-embedding-ada-002"
        };
        
        var content = new StringContent(JsonSerializer.Serialize(requestBody), Encoding.UTF8, "application/json");
        var response = await client.PostAsync("https://api.openai.com/v1/embeddings", content);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new Exception($"Failed to generate embedding: {error}");
        }

        var jsonDoc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var embedding = jsonDoc.RootElement
            .GetProperty("data")[0]
            .GetProperty("embedding")
            .EnumerateArray()
            .Select(e => e.GetDouble())
            .ToList();
            
        return embedding;
    }
}
