using GanttStudio.Core.Calendar;
using GanttStudio.Core.Model;

namespace GanttStudio.Core.Scheduling;

/// <summary>What happens to the other date when the start date is edited.</summary>
public enum StartEditBehavior
{
    /// <summary>Keep the duration, moving the finish date (default, like most planning tools).</summary>
    KeepDuration = 0,
    /// <summary>Keep the finish date, changing the duration.</summary>
    KeepFinish = 1,
}

/// <summary>What happens when the duration is edited.</summary>
public enum DurationEditBehavior
{
    /// <summary>Adjust the finish date (default).</summary>
    AdjustFinish = 0,
    /// <summary>Adjust the start date.</summary>
    AdjustStart = 1,
}

/// <summary>Validated field edits for a single row. All methods throw <see cref="ScheduleEditException"/> on invalid input.</summary>
public static class TaskEditor
{
    public static void SetStart(TaskItem t, DateOnly start, WorkCalendar cal, StartEditBehavior behavior)
    {
        if (t.IsMilestone)
        {
            t.Start = t.Finish = start;
            return;
        }
        if (behavior == StartEditBehavior.KeepFinish)
        {
            if (start > t.Finish) throw new ScheduleEditException("The start date can't be after the finish date.");
            t.Start = start;
            return;
        }
        var duration = Math.Max(1, cal.Duration(t.Start, t.Finish));
        t.Start = start;
        t.Finish = cal.FinishFromDuration(start, duration);
        if (t.Finish < t.Start) t.Finish = t.Start;
    }

    public static void SetFinish(TaskItem t, DateOnly finish)
    {
        if (t.IsMilestone)
        {
            t.Start = t.Finish = finish;
            return;
        }
        if (finish < t.Start) throw new ScheduleEditException("The finish date can't be before the start date.");
        t.Finish = finish;
    }

    public static void SetDates(TaskItem t, DateOnly start, DateOnly finish)
    {
        if (finish < start) throw new ScheduleEditException("The finish date can't be before the start date.");
        t.Start = start;
        t.Finish = t.IsMilestone ? start : finish;
    }

    public static void SetDuration(TaskItem t, int duration, WorkCalendar cal, DurationEditBehavior behavior)
    {
        if (t.IsMilestone) return;
        if (duration < 1) throw new ScheduleEditException("A task must last at least one day. Use a milestone for a zero-length event.");
        if (duration > 36500) throw new ScheduleEditException("That duration is too long.");
        if (behavior == DurationEditBehavior.AdjustStart)
            t.Start = cal.StartFromDuration(t.Finish, duration);
        else
            t.Finish = cal.FinishFromDuration(t.Start, duration);
    }

    /// <summary>Sets progress and keeps the status consistent with it.</summary>
    public static void SetProgress(TaskItem t, double progress)
    {
        if (!double.IsFinite(progress)) throw new ScheduleEditException("Progress must be a number between 0 and 100.");
        t.Progress = Math.Round(Math.Clamp(progress, 0, 100), 1);
        if (t.IsSection) t.ManualProgress = true;
        if (t.Progress >= 100) t.Status = WorkStatus.Completed;
        else if (t.Status != WorkStatus.OnHold)
            t.Status = t.Progress > 0 ? WorkStatus.InProgress : WorkStatus.NotStarted;
    }

    /// <summary>Sets the status and keeps progress consistent with it.</summary>
    public static void SetStatus(TaskItem t, WorkStatus status)
    {
        t.Status = status;
        switch (status)
        {
            case WorkStatus.Completed:
                t.Progress = 100;
                break;
            case WorkStatus.NotStarted:
                t.Progress = 0;
                break;
            case WorkStatus.InProgress when t.Progress >= 100:
                t.Progress = 90;
                break;
        }
    }

    /// <summary>Converts a row to another kind, preserving dates sensibly.</summary>
    public static void ChangeKind(TaskItem t, TaskKind kind, WorkCalendar cal, int defaultDuration, bool hasChildren)
    {
        if (t.Kind == kind) return;
        if (hasChildren && kind != TaskKind.Section)
            throw new ScheduleEditException("A row with subtasks must stay a section. Move or outdent its subtasks first.");
        if (kind == TaskKind.Milestone)
        {
            t.Finish = t.Start;
        }
        else if (t.Kind == TaskKind.Milestone)
        {
            t.Finish = cal.FinishFromDuration(t.Start, Math.Max(1, defaultDuration));
        }
        t.Kind = kind;
    }
}

/// <summary>A user-facing validation error for an edit.</summary>
public sealed class ScheduleEditException(string message) : Exception(message);
