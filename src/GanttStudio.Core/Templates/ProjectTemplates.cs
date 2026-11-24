using GanttStudio.Core.Model;
using GanttStudio.Core.Scheduling;

namespace GanttStudio.Core.Templates;

public enum ProjectTemplateKind
{
    Blank,
    Production,
    SoftwareRelease,
    Construction,
    Academic,
}

public sealed record ProjectTemplateInfo(ProjectTemplateKind Kind, string Name, string Description);

/// <summary>Starting points for new projects.</summary>
public static class ProjectTemplates
{
    public static IReadOnlyList<ProjectTemplateInfo> All { get; } =
    [
        new(ProjectTemplateKind.Blank, "Blank project", "An empty plan ready for your own sections and tasks."),
        new(ProjectTemplateKind.Production, "Production schedule", "Production, assembly and finalisation phases with inspections and delivery."),
        new(ProjectTemplateKind.SoftwareRelease, "Software release", "Discovery, build, testing and launch with milestones."),
        new(ProjectTemplateKind.Construction, "Construction works", "Site preparation, structure, fit-out and handover."),
        new(ProjectTemplateKind.Academic, "Academic assignment", "Research, drafting, review and submission."),
    ];

    public static Project Create(ProjectTemplateKind kind, string name, DateOnly start, string? sheetName = null)
    {
        var project = new Project { Name = string.IsNullOrWhiteSpace(name) ? "Untitled project" : name.Trim(), StartDate = start };
        var sheet = new Sheet { Name = sheetName ?? "Plan" };
        project.Sheets.Add(sheet);
        var b = new PlanBuilder(sheet, project.Calendar, start);
        switch (kind)
        {
            case ProjectTemplateKind.Production:
                BuildProduction(b);
                break;
            case ProjectTemplateKind.SoftwareRelease:
                BuildSoftware(b, project);
                break;
            case ProjectTemplateKind.Construction:
                BuildConstruction(b);
                break;
            case ProjectTemplateKind.Academic:
                BuildAcademic(b);
                break;
        }
        if (kind != ProjectTemplateKind.Blank) sheet.Chart.PixelsPerDay = 9;
        ScheduleEngine.RecalculateAll(project);
        return project;
    }

    private static void BuildProduction(PlanBuilder b)
    {
        b.Section("Production", s => s
                .Task("Creating the moulds", 0, 8, key: "moulds", assigned: "Tooling")
                .Task("Preparing materials", 3, 6, key: "materials", assigned: "Procurement")
                .Task("Initial production", 9, 10, key: "initial", assigned: "Line A")
                .Task("Quality inspection", 19, 3, key: "qa1", assigned: "Quality"),
            key: "production")
         .Section("Assembly", s => s
                .Task("Preparing components", 21, 5, key: "components", assigned: "Line B")
                .Task("Main assembly", 26, 9, key: "assembly", assigned: "Line B")
                .Task("Testing", 35, 4, key: "testing", assigned: "Quality"),
            key: "assemblyPhase")
         .Section("Finalisation", s => s
                .Task("Final inspection", 39, 2, key: "final", assigned: "Quality")
                .Task("Packaging", 41, 3, key: "packaging", assigned: "Logistics")
                .Task("Delivery", 44, 2, key: "delivery", assigned: "Logistics")
                .Milestone("Order delivered", 46, key: "delivered"),
            key: "finalisation");
        b.Link("moulds", "initial").Link("materials", "initial").Link("initial", "qa1")
         .Link("qa1", "components").Link("components", "assembly").Link("assembly", "testing")
         .Link("testing", "final").Link("final", "packaging").Link("packaging", "delivery").Link("delivery", "delivered");
    }

    private static void BuildSoftware(PlanBuilder b, Project project)
    {
        b.Section("Discovery", s => s
                .Task("Stakeholder interviews", 0, 4, key: "interviews")
                .Task("Requirements specification", 4, 5, key: "spec")
                .Milestone("Scope signed off", 9, key: "scope"))
         .Section("Build", s => s
                .Task("Architecture & design", 9, 5, key: "design")
                .Task("Core features", 14, 15, key: "core")
                .Task("Integrations", 22, 8, key: "integrations")
                .Task("Documentation", 26, 6, key: "docs"))
         .Section("Testing", s => s
                .Task("System testing", 30, 6, key: "systest")
                .Task("User acceptance testing", 36, 5, key: "uat")
                .Task("Bug fixing", 36, 7, key: "fixes"))
         .Section("Launch", s => s
                .Task("Release preparation", 43, 3, key: "prep")
                .Milestone("Go live", 46, key: "golive"));
        b.Link("interviews", "spec").Link("spec", "scope").Link("scope", "design").Link("design", "core")
         .Link("core", "systest").Link("integrations", "systest").Link("systest", "uat").Link("uat", "fixes", DependencyType.StartToStart)
         .Link("fixes", "prep").Link("prep", "golive");
    }

    private static void BuildConstruction(PlanBuilder b)
    {
        b.Section("Site preparation", s => s
                .Task("Surveys & permits", 0, 10, key: "permits")
                .Task("Site clearance", 10, 5, key: "clearance")
                .Task("Groundworks", 15, 10, key: "ground"))
         .Section("Structure", s => s
                .Task("Foundations", 25, 10, key: "foundations")
                .Task("Frame", 35, 15, key: "frame")
                .Task("Roof", 50, 8, key: "roof")
                .Milestone("Watertight", 58, key: "watertight"))
         .Section("Fit-out", s => s
                .Task("First fix services", 58, 10, key: "firstfix")
                .Task("Plastering", 68, 8, key: "plaster")
                .Task("Second fix & finishes", 76, 12, key: "secondfix"))
         .Section("Handover", s => s
                .Task("Snagging", 88, 5, key: "snag")
                .Milestone("Practical completion", 93, key: "complete"));
        b.Link("permits", "clearance").Link("clearance", "ground").Link("ground", "foundations").Link("foundations", "frame")
         .Link("frame", "roof").Link("roof", "watertight").Link("watertight", "firstfix").Link("firstfix", "plaster")
         .Link("plaster", "secondfix").Link("secondfix", "snag").Link("snag", "complete");
    }

    private static void BuildAcademic(PlanBuilder b)
    {
        b.Section("Research", s => s
                .Task("Choose topic & question", 0, 3, key: "topic")
                .Task("Literature review", 3, 10, key: "lit")
                .Task("Data collection", 8, 10, key: "data"))
         .Section("Writing", s => s
                .Task("Outline", 13, 2, key: "outline")
                .Task("First draft", 18, 10, key: "draft")
                .Task("Supervisor feedback", 28, 4, key: "feedback"))
         .Section("Submission", s => s
                .Task("Revisions", 32, 5, key: "revise")
                .Task("Proofreading & references", 37, 3, key: "proof")
                .Milestone("Submit", 40, key: "submit"));
        b.Link("topic", "lit").Link("lit", "outline").Link("data", "draft").Link("outline", "draft")
         .Link("draft", "feedback").Link("feedback", "revise").Link("revise", "proof").Link("proof", "submit");
    }

    /// <summary>
    /// A realistic, partly completed project used for the welcome screen sample, the
    /// smoke test and screenshots. <paramref name="today"/> anchors progress so the sample
    /// always looks "in flight".
    /// </summary>
    public static Project CreateSample(DateOnly today)
    {
        var start = today.AddDays(-24);
        var project = Create(ProjectTemplateKind.Production, "Production line refit", start, "Production plan");
        project.Subtitle = "Moulding, assembly and delivery schedule";
        project.Owner = "Operations";
        var catTooling = new Category { Name = "Tooling", Color = RgbColor.FromHex("#5B8DB8") };
        var catQuality = new Category { Name = "Quality", Color = RgbColor.FromHex("#6FA38A") };
        var catLogistics = new Category { Name = "Logistics", Color = RgbColor.FromHex("#D08A4E") };
        project.Categories.AddRange([catTooling, catQuality, catLogistics]);

        var sheet = project.Sheets[0];
        foreach (var t in sheet.Tasks)
        {
            if (t.Kind != TaskKind.Task) continue;
            if (t.Finish < today) TaskEditor.SetProgress(t, 100);
            else if (t.Start <= today)
            {
                var total = Math.Max(1, project.Calendar.Duration(t.Start, t.Finish));
                var done = project.Calendar.Duration(t.Start, today);
                TaskEditor.SetProgress(t, Math.Round(100.0 * done / total / 5) * 5);
            }
            t.CategoryId = t.AssignedTo switch
            {
                "Quality" => catQuality.Id,
                "Logistics" => catLogistics.Id,
                _ => catTooling.Id,
            };
        }
        var materials = sheet.Tasks.First(t => t.Name == "Preparing materials");
        materials.Notes = "Resin supplier confirmed. Second batch arrives week 3.";
        materials.Priority = TaskPriority.High;
        var inspection = sheet.Tasks.First(t => t.Name == "Quality inspection");
        inspection.Description = "Dimensional checks and surface finish against the approved sample.";
        var delivered = sheet.Tasks.First(t => t.Name == "Order delivered");
        delivered.Color = RgbColor.FromHex("#C2453D");
        delivered.Description = "Customer acceptance at the distribution centre.";

        foreach (var t in sheet.Tasks)
        {
            t.BaselineStart = t.Start;
            t.BaselineFinish = t.Finish;
        }
        // A little slippage against the baseline makes the comparison meaningful.
        var initial = sheet.Tasks.First(t => t.Name == "Initial production");
        initial.Finish = project.Calendar.Shift(initial.Finish, 2);

        var secondSheet = new Sheet { Name = "Tooling detail" };
        var b = new PlanBuilder(secondSheet, project.Calendar, start);
        b.Section("Mould design", s => s
                .Task("CAD modelling", 0, 4, progress: 100, key: "cad")
                .Task("Flow simulation", 4, 2, progress: 100, key: "sim"))
         .Section("Mould manufacture", s => s
                .Task("CNC machining", 6, 5, progress: 100, key: "cnc")
                .Task("Polishing", 11, 2, progress: 100, key: "polish")
                .Milestone("Mould approved", 13, key: "approved", progress: 100));
        b.Link("cad", "sim").Link("sim", "cnc").Link("cnc", "polish").Link("polish", "approved");
        project.Sheets.Add(secondSheet);

        ScheduleEngine.RecalculateAll(project);
        return project;
    }
}
