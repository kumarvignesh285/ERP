using Microsoft.EntityFrameworkCore;
using ERP.Data;
using ERP.Interfaces;
using ERP.Models;

namespace ERP.Services;

public class CRMService : ICRMService
{
    private readonly AppDbContext _context;

    public CRMService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<Lead>> GetLeadsAsync()
    {
        return await _context.Leads.Include(l => l.AssignedToEmployee).Where(l => l.IsActive).ToListAsync();
    }

    public async Task<Lead?> GetLeadByIdAsync(int id)
    {
        return await _context.Leads
            .Include(l => l.AssignedToEmployee)
            .Include(l => l.FollowUps)
            .Include(l => l.Opportunities)
            .FirstOrDefaultAsync(l => l.Id == id);
    }

    public async Task<Lead> SaveLeadAsync(Lead lead)
    {
        if (string.IsNullOrWhiteSpace(lead.LeadName))
            throw new InvalidOperationException("Lead name is required.");

        lead.LeadName = lead.LeadName.Trim();

        if (lead.AssignedToEmployeeId.HasValue && lead.AssignedToEmployeeId.Value > 0)
        {
            var emp = await _context.Employees.FirstOrDefaultAsync(e => e.Id == lead.AssignedToEmployeeId.Value);
            if (emp != null)
            {
                lead.AssignedTo = emp.EmployeeName;
            }
        }

        if (lead.Id == 0)
        {
            _context.Leads.Add(lead);
        }
        else
        {
            var existing = await _context.Leads.FirstOrDefaultAsync(l => l.Id == lead.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Lead not found or access denied for the current company context.");
            }
            lead.CompanyId = existing.CompanyId;
            lead.CreatedAt = existing.CreatedAt;
            lead.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(lead);
            lead = existing;
        }
        await _context.SaveChangesAsync();
        return lead;
    }

    public async Task<(bool Success, string Message)> DeleteLeadAsync(int id)
    {
        var item = await _context.Leads.FindAsync(id);
        if (item == null) return (false, "Lead not found or already removed.");

        var hasFollowUps = await _context.FollowUps.AnyAsync(f => f.LeadId == id && f.IsActive);
        if (hasFollowUps)
            return (false, $"Lead '{item.LeadName}' cannot be deleted because active follow-ups are scheduled for this lead.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Lead '{item.LeadName}' deleted successfully.");
    }

    public async Task<List<FollowUp>> GetFollowUpsAsync()
    {
        return await _context.FollowUps.Include(f => f.Lead).Where(f => f.IsActive).ToListAsync();
    }

    public async Task<FollowUp?> GetFollowUpByIdAsync(int id)
    {
        return await _context.FollowUps.Include(f => f.Lead).FirstOrDefaultAsync(f => f.Id == id);
    }

    public async Task<FollowUp> SaveFollowUpAsync(FollowUp followUp)
    {
        if (followUp.LeadId <= 0)
            throw new InvalidOperationException("Lead selection is required.");

        if (followUp.Id == 0)
        {
            _context.FollowUps.Add(followUp);
        }
        else
        {
            var existing = await _context.FollowUps.FirstOrDefaultAsync(f => f.Id == followUp.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("FollowUp not found or access denied for the current company context.");
            }
            followUp.CompanyId = existing.CompanyId;
            followUp.CreatedAt = existing.CreatedAt;
            followUp.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(followUp);
            followUp = existing;
        }
        await _context.SaveChangesAsync();
        return followUp;
    }

    public async Task<(bool Success, string Message)> DeleteFollowUpAsync(int id)
    {
        var item = await _context.FollowUps.FindAsync(id);
        if (item == null) return (false, "Follow-up record not found or already removed.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, "Follow-up record deleted successfully.");
    }

    public async Task<List<Opportunity>> GetOpportunitiesAsync()
    {
        return await _context.Opportunities.Include(o => o.Lead).Where(o => o.IsActive).ToListAsync();
    }

    public async Task<Opportunity?> GetOpportunityByIdAsync(int id)
    {
        return await _context.Opportunities.Include(o => o.Lead).FirstOrDefaultAsync(o => o.Id == id);
    }

    public async Task<Opportunity> SaveOpportunityAsync(Opportunity opportunity)
    {
        if (string.IsNullOrWhiteSpace(opportunity.OpportunityName))
            throw new InvalidOperationException("Opportunity Name is required.");
        if (opportunity.LeadId <= 0)
            throw new InvalidOperationException("Lead selection is required.");

        if (opportunity.Id == 0)
        {
            _context.Opportunities.Add(opportunity);
        }
        else
        {
            var existing = await _context.Opportunities.FirstOrDefaultAsync(o => o.Id == opportunity.Id);
            if (existing == null)
            {
                throw new UnauthorizedAccessException("Opportunity not found or access denied for the current company context.");
            }
            opportunity.CompanyId = existing.CompanyId;
            opportunity.CreatedAt = existing.CreatedAt;
            opportunity.CreatedBy = existing.CreatedBy;
            _context.Entry(existing).CurrentValues.SetValues(opportunity);
            opportunity = existing;
        }
        await _context.SaveChangesAsync();
        return opportunity;
    }

    public async Task<(bool Success, string Message)> DeleteOpportunityAsync(int id)
    {
        var item = await _context.Opportunities.FindAsync(id);
        if (item == null) return (false, "Opportunity not found or already removed.");

        item.IsActive = false;
        await _context.SaveChangesAsync();
        return (true, $"Opportunity '{item.OpportunityName}' deleted successfully.");
    }
}
