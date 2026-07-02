using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using Gregbev.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Gregbev.Infrastructure;

public static class DbSeeder
{
    public static async Task SeedAsync(
        UserManager<ApplicationUser> userMgr,
        RoleManager<IdentityRole<Guid>> roleMgr,
        AppDbContext db)
    {
        // Roles
        foreach (var r in Enum.GetNames<UserRole>())
            if (!await roleMgr.RoleExistsAsync(r))
                await roleMgr.CreateAsync(new IdentityRole<Guid>(r));

        // Default org
        var orgId = Guid.Parse("11111111-0000-0000-0000-000000000001");
        if (!await db.Organisations.AnyAsync(o => o.Id == orgId))
        {
            db.Organisations.Add(new Organisation
            {
                Id = orgId, Name = "Gregbev Enterprise (Pty) Ltd.",
                LmeNumber = "LME-00001", Email = "admin@gregbev.co.za",
                Phone = "053 285 0842", Address = "05 Magnolia Street, Kuruman, 8460"
            });
            await db.SaveChangesAsync();
        }

        // SuperAdmin
        const string adminEmail = "admin@gregbev.co.za";
        if (await userMgr.FindByEmailAsync(adminEmail) == null)
        {
            var admin = new ApplicationUser
            {
                UserName = adminEmail, Email = adminEmail,
                FirstName = "System", LastName = "Admin",
                Role = UserRole.SuperAdmin, OrganisationId = orgId,
                IsActive = true, EmailConfirmed = true
            };
            await userMgr.CreateAsync(admin, "Admin@123!");
            await userMgr.AddToRoleAsync(admin, UserRole.SuperAdmin.ToString());
        }

        // EOT Crane template
        if (!await db.FormTemplates.AnyAsync(t => t.OrganisationId == orgId))
        {
            db.FormTemplates.Add(new FormTemplate
            {
                OrganisationId       = orgId,
                Name                 = "EOT Crane Service Checklist",
                Category             = TemplateCategory.EotCrane,
                Status               = TemplateStatus.Active,
                Version              = 1,
                GeneratesCertificate = true,
                ExpiryRulesJson      = """{"has6Monthly":true,"has12Monthly":true,"hasManRiding":false}""",
                PublishedAt          = DateTimeOffset.UtcNow,
                Sections = [
                    new FormSection { Title = "Pre-Examination Check", SortOrder = 0, Fields = [
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check log book for any noted defects", SortOrder = 0, IsDefectTrackable = true, IsRequired = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Ensure pre-inspection book is updated and in good condition", SortOrder = 1, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check that crane remote is available and in good condition", SortOrder = 2, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check that access keys are available and in a lockable safe area", SortOrder = 3, IsDefectTrackable = true },
                    ]},
                    new FormSection { Title = "Structure 1 (Facing Crab)", SortOrder = 1, Fields = [
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check condition of buffers, ensure they are not worn", SortOrder = 0, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check that L/T buffer mounting plate & bolts is not worn", SortOrder = 1, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.Measurement, Label = "Wheel flange size (Inner)", Unit = "mm", SortOrder = 2 },
                        new FormField { FieldType = FieldType.Measurement, Label = "Wheel flange size (Outer)", Unit = "mm", SortOrder = 3 },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Ensure long travel running wheel surface is not worn", SortOrder = 4, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.MeasurementPair, Label = "Long travel brake gaps", Unit = "mm", Unit2 = "mm", SortOrder = 5 },
                    ]},
                    new FormSection { Title = "Bottom Block", SortOrder = 2, Fields = [
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Ensure hook is able to swivel freely", SortOrder = 0, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check for excessive hook wear", SortOrder = 1, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Check hook safety latch for proper operation", SortOrder = 2, IsDefectTrackable = true },
                        new FormField { FieldType = FieldType.YesNoNA, Label = "Measure ropes for wear and inspect condition of M/H & A/H", SortOrder = 3, IsDefectTrackable = true },
                    ]},
                    new FormSection { Title = "Inspection Outcome", SortOrder = 3, Fields = [
                        new FormField { FieldType = FieldType.GPS,        Label = "Inspection location (GPS)", SortOrder = 0 },
                        new FormField { FieldType = FieldType.DefectText, Label = "Defect identification notes", SortOrder = 1 },
                        new FormField { FieldType = FieldType.Signature,  Label = "Inspector signature", SortOrder = 2, IsRequired = true },
                        new FormField { FieldType = FieldType.Signature,  Label = "Client representative signature", SortOrder = 3 },
                    ]},
                ]
            });
            await db.SaveChangesAsync();
        }
    }
}
