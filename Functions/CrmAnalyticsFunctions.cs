using CrmApp.Models;
using CrmApp.Services;
using Daemo.SDK;
using MongoDB.Driver;

namespace CrmApp.Functions;

public class CrmAnalyticsFunctions
{
    private readonly CrmService _crmService;

    public CrmAnalyticsFunctions(CrmService crmService)
    {
        _crmService = crmService;
    }

    // ========================================
    // DEAL ANALYTICS FUNCTIONS
    // ========================================

    [DaemoFunction("Gets deals filtered by stage, with automatic owner filtering for SalesReps.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Deal>> GetDealsByStage(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("The deal stage to filter by.")] DealStage stage)
    {
        var ownerId = role == "SalesRep" ? contextOwnerId : null;
        return await _crmService.GetAllDealsAsync(ownerId, stage);
    }

    [DaemoFunction("Gets deals with amount within a specified range.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Deal>> GetDealsByAmountRange(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Minimum deal amount (inclusive).")] double minAmount,
        [ParameterDescription("Maximum deal amount (inclusive).")] double maxAmount)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        return allDeals
            .Where(d => d.DealAmount >= minAmount && d.DealAmount <= maxAmount)
            .ToList();
    }

    [DaemoFunction("Gets deals closing within a specified number of days from today.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Deal>> GetDealsClosingSoon(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Number of days to look ahead.")] int daysAhead = 30)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var targetDate = DateTime.UtcNow.AddDays(daysAhead);
        
        return allDeals
            .Where(d => d.ExpectedCloseDate.HasValue && 
                       d.ExpectedCloseDate.Value <= targetDate &&
                       d.ExpectedCloseDate.Value >= DateTime.UtcNow &&
                       d.Stage != DealStage.ClosedWon &&
                       d.Stage != DealStage.ClosedLost)
            .OrderBy(d => d.ExpectedCloseDate)
            .ToList();
    }

    [DaemoFunction("Calculates the total pipeline value, optionally filtered by stage.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetPipelineValue(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Optional stage filter.")] DealStage? stage = null)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId, stage) 
            : await _crmService.GetAllDealsAsync(null, stage);
        
        // Only count open deals
        var openDeals = allDeals.Where(d => 
            d.Stage != DealStage.ClosedWon && 
            d.Stage != DealStage.ClosedLost).ToList();
        
        return new
        {
            TotalValue = openDeals.Sum(d => d.DealAmount),
            WeightedValue = openDeals.Sum(d => d.DealAmount * (d.Probability / 100.0)),
            DealCount = openDeals.Count,
            Stage = stage?.ToString() ?? "All Stages"
        };
    }

    [DaemoFunction("Gets pipeline statistics broken down by deal stage.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetPipelineByStage(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var summary = allDeals
            .GroupBy(d => d.Stage)
            .Select(g => new
            {
                Stage = g.Key.ToString(),
                Count = g.Count(),
                TotalValue = g.Sum(d => d.DealAmount),
                WeightedValue = g.Sum(d => d.DealAmount * (d.Probability / 100.0)),
                AverageDealSize = g.Average(d => d.DealAmount),
                AverageProbability = g.Average(d => d.Probability)
            })
            .OrderBy(s => s.Stage)
            .ToList();
        
        return new
        {
            ByStage = summary,
            TotalPipeline = summary.Sum(s => s.TotalValue),
            TotalWeighted = summary.Sum(s => s.WeightedValue),
            TotalDeals = summary.Sum(s => s.Count)
        };
    }

    [DaemoFunction("Calculates win rate and other conversion metrics.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetWinRateMetrics(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var closedDeals = allDeals.Where(d => 
            d.Stage == DealStage.ClosedWon || 
            d.Stage == DealStage.ClosedLost).ToList();
        
        var wonDeals = closedDeals.Where(d => d.Stage == DealStage.ClosedWon).ToList();
        var lostDeals = closedDeals.Where(d => d.Stage == DealStage.ClosedLost).ToList();
        
        return new
        {
            WinRate = closedDeals.Count > 0 
                ? (double)wonDeals.Count / closedDeals.Count * 100 
                : 0,
            TotalClosed = closedDeals.Count,
            Won = wonDeals.Count,
            Lost = lostDeals.Count,
            TotalWonValue = wonDeals.Sum(d => d.DealAmount),
            TotalLostValue = lostDeals.Sum(d => d.DealAmount),
            AverageWonDealSize = wonDeals.Any() ? wonDeals.Average(d => d.DealAmount) : 0,
            AverageLostDealSize = lostDeals.Any() ? lostDeals.Average(d => d.DealAmount) : 0
        };
    }

    [DaemoFunction("Calculates average time to close deals (deal velocity).", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetDealVelocity(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var closedDeals = allDeals
            .Where(d => d.ActualCloseDate.HasValue && 
                       (d.Stage == DealStage.ClosedWon || d.Stage == DealStage.ClosedLost))
            .ToList();
        
        if (!closedDeals.Any())
        {
            return new { Message = "No closed deals found", AverageDaysToClose = 0 };
        }
        
        var velocityData = closedDeals.Select(d => new
        {
            Deal = d,
            DaysToClose = (d.ActualCloseDate!.Value - d.CreatedAt).TotalDays
        }).ToList();
        
        return new
        {
            AverageDaysToClose = velocityData.Average(v => v.DaysToClose),
            MedianDaysToClose = GetMedian(velocityData.Select(v => v.DaysToClose).ToList()),
            FastestDeal = velocityData.MinBy(v => v.DaysToClose)?.DaysToClose,
            SlowestDeal = velocityData.MaxBy(v => v.DaysToClose)?.DaysToClose,
            TotalClosedDeals = closedDeals.Count
        };
    }

    [DaemoFunction("Gets deals associated with a specific contact.", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Deal>> GetDealsByContact(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("The contact ID.")] string contactId)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        return allDeals
            .Where(d => d.Contacts.Contains(contactId))
            .OrderByDescending(d => d.UpdatedAt)
            .ToList();
    }

    [DaemoFunction("Gets recent deal activity (deals updated in the last N days).", 
        Category = "Deal Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Deal>> GetRecentDealActivity(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Number of days to look back.")] int daysBack = 7)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var cutoffDate = DateTime.UtcNow.AddDays(-daysBack);
        
        return allDeals
            .Where(d => d.UpdatedAt >= cutoffDate)
            .OrderByDescending(d => d.UpdatedAt)
            .ToList();
    }

    // ========================================
    // CONTACT INTELLIGENCE FUNCTIONS
    // ========================================

    [DaemoFunction("Searches contacts by name (first or last name).", 
        Category = "Contact Intelligence", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Contact>> SearchContactsByName(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Name to search for (partial match).")] string searchName)
    {
        var allContacts = role == "SalesRep" 
            ? await _crmService.GetAllContactsAsync(contextOwnerId) 
            : await _crmService.GetAllContactsAsync();
        
        var searchLower = searchName.ToLower();
        
        return allContacts
            .Where(c => c.FirstName.ToLower().Contains(searchLower) || 
                       c.LastName.ToLower().Contains(searchLower))
            .OrderBy(c => c.LastName)
            .ThenBy(c => c.FirstName)
            .ToList();
    }

    [DaemoFunction("Gets all contacts from a specific company.", 
        Category = "Contact Intelligence", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Contact>> GetContactsByCompany(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Company name to search for (partial match).")] string companyName)
    {
        var allContacts = role == "SalesRep" 
            ? await _crmService.GetAllContactsAsync(contextOwnerId) 
            : await _crmService.GetAllContactsAsync();
        
        var searchLower = companyName.ToLower();
        
        return allContacts
            .Where(c => c.Company.ToLower().Contains(searchLower))
            .OrderBy(c => c.Company)
            .ThenBy(c => c.LastName)
            .ToList();
    }

    [DaemoFunction("Gets detailed contact information including associated deals and notes.", 
        Category = "Contact Intelligence", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetContactDetails(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("The contact ID.")] string contactId)
    {
        var contact = await _crmService.GetContactByIdAsync(contactId);
        if (contact == null)
        {
            return new { Error = "Contact not found" };
        }
        
        // Check permission for SalesReps
        if (role == "SalesRep" && contact.OwnerId != contextOwnerId)
        {
            return new { Error = "Permission denied" };
        }
        
        // Get associated deals
        var allDeals = await _crmService.GetAllDealsAsync();
        var contactDeals = allDeals
            .Where(d => d.Contacts.Contains(contactId))
            .OrderByDescending(d => d.UpdatedAt)
            .ToList();
        
        // Get associated notes
        var notes = await _crmService.GetNotesAsync(null, null, contactId);
        
        return new
        {
            Contact = contact,
            AssociatedDeals = contactDeals.Select(d => new
            {
                d.Id,
                d.Title,
                d.Stage,
                d.DealAmount,
                d.Probability,
                d.ExpectedCloseDate
            }),
            RecentNotes = notes.Take(10).Select(n => new
            {
                n.Id,
                n.Title,
                n.MeetingDate,
                n.CreatedAt
            }),
            TotalDeals = contactDeals.Count,
            TotalDealValue = contactDeals.Sum(d => d.DealAmount),
            OpenDeals = contactDeals.Count(d => 
                d.Stage != DealStage.ClosedWon && 
                d.Stage != DealStage.ClosedLost)
        };
    }

    [DaemoFunction("Gets contacts with no recent activity (inactive contacts).", 
        Category = "Contact Intelligence", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<List<Contact>> GetInactiveContacts(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Number of days to consider a contact inactive.")] int inactiveDays = 90)
    {
        var allContacts = role == "SalesRep" 
            ? await _crmService.GetAllContactsAsync(contextOwnerId) 
            : await _crmService.GetAllContactsAsync();
        
        var cutoffDate = DateTime.UtcNow.AddDays(-inactiveDays);
        
        // Contacts are inactive if they haven't been updated recently
        return allContacts
            .Where(c => c.UpdatedAt < cutoffDate)
            .OrderBy(c => c.UpdatedAt)
            .ToList();
    }

    [DaemoFunction("Gets engagement metrics for contacts (deal count, total value, etc).", 
        Category = "Contact Intelligence", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetContactEngagementMetrics(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role)
    {
        var allContacts = role == "SalesRep" 
            ? await _crmService.GetAllContactsAsync(contextOwnerId) 
            : await _crmService.GetAllContactsAsync();
        
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var contactMetrics = allContacts.Select(c => {
            var contactDeals = allDeals.Where(d => d.Contacts.Contains(c.Id)).ToList();
            return new
            {
                ContactId = c.Id,
                ContactName = $"{c.FirstName} {c.LastName}",
                Company = c.Company,
                TotalDeals = contactDeals.Count,
                TotalValue = contactDeals.Sum(d => d.DealAmount),
                WonDeals = contactDeals.Count(d => d.Stage == DealStage.ClosedWon),
                OpenDeals = contactDeals.Count(d => 
                    d.Stage != DealStage.ClosedWon && 
                    d.Stage != DealStage.ClosedLost),
                LastActivity = c.UpdatedAt
            };
        })
        .OrderByDescending(m => m.TotalValue)
        .ToList();
        
        return new
        {
            TopContacts = contactMetrics.Take(10),
            TotalContacts = allContacts.Count,
            ContactsWithDeals = contactMetrics.Count(m => m.TotalDeals > 0),
            ContactsWithoutDeals = contactMetrics.Count(m => m.TotalDeals == 0)
        };
    }

    // ========================================
    // TIME-BASED ANALYTICS FUNCTIONS
    // ========================================

    [DaemoFunction("Gets deal statistics for a specific date range.", 
        Category = "Time Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetDealsInDateRange(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Start date (ISO format: YYYY-MM-DD).")] string startDate,
        [ParameterDescription("End date (ISO format: YYYY-MM-DD).")] string endDate)
    {
        if (!DateTime.TryParse(startDate, out var start) || !DateTime.TryParse(endDate, out var end))
        {
            return new { Error = "Invalid date format. Use YYYY-MM-DD format." };
        }
        
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var dealsInRange = allDeals
            .Where(d => d.CreatedAt >= start && d.CreatedAt <= end)
            .ToList();
        
        return new
        {
            DateRange = $"{startDate} to {endDate}",
            TotalDeals = dealsInRange.Count,
            TotalValue = dealsInRange.Sum(d => d.DealAmount),
            DealsByStage = dealsInRange.GroupBy(d => d.Stage).Select(g => new
            {
                Stage = g.Key.ToString(),
                Count = g.Count(),
                Value = g.Sum(d => d.DealAmount)
            }),
            ClosedDeals = dealsInRange.Count(d => 
                d.Stage == DealStage.ClosedWon || 
                d.Stage == DealStage.ClosedLost),
            WonDeals = dealsInRange.Count(d => d.Stage == DealStage.ClosedWon)
        };
    }

    [DaemoFunction("Gets monthly deal creation trends.", 
        Category = "Time Analytics", 
        Roles = new[] { "SalesRep", "SalesManager", "Admin" })]
    public async Task<object> GetMonthlyDealTrends(
        [FromDaemoContext("ownerId")] string contextOwnerId,
        [FromDaemoContext("role")] string role,
        [ParameterDescription("Number of months to analyze.")] int monthsBack = 6)
    {
        var allDeals = role == "SalesRep" 
            ? await _crmService.GetAllDealsAsync(contextOwnerId) 
            : await _crmService.GetAllDealsAsync();
        
        var cutoffDate = DateTime.UtcNow.AddMonths(-monthsBack);
        var recentDeals = allDeals.Where(d => d.CreatedAt >= cutoffDate).ToList();
        
        var monthlyData = recentDeals
            .GroupBy(d => new { d.CreatedAt.Year, d.CreatedAt.Month })
            .Select(g => new
            {
                Year = g.Key.Year,
                Month = g.Key.Month,
                MonthName = new DateTime(g.Key.Year, g.Key.Month, 1).ToString("MMM yyyy"),
                DealsCreated = g.Count(),
                TotalValue = g.Sum(d => d.DealAmount),
                AverageDealSize = g.Average(d => d.DealAmount)
            })
            .OrderBy(m => m.Year)
            .ThenBy(m => m.Month)
            .ToList();
        
        return new
        {
            MonthsAnalyzed = monthsBack,
            MonthlyTrends = monthlyData,
            TotalDealsInPeriod = recentDeals.Count,
            TotalValueInPeriod = recentDeals.Sum(d => d.DealAmount)
        };
    }

    // ========================================
    // HELPER METHODS
    // ========================================

    private static double GetMedian(List<double> values)
    {
        if (!values.Any()) return 0;
        
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        
        return sorted.Count % 2 == 0 
            ? (sorted[mid - 1] + sorted[mid]) / 2.0 
            : sorted[mid];
    }
}
