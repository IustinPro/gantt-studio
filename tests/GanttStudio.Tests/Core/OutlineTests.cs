using GanttStudio.Core.Model;
using GanttStudio.Core.Outline;
using static GanttStudio.Tests.SheetFactory;

namespace GanttStudio.Tests.Core;

public class OutlineTests
{
    [Fact]
    public void Wbs_numbers_follow_hierarchy()
    {
        var s = Outline("Production:0", "Moulds:1", "Materials:1", "Assembly:0", "Prep:1", "Sub:2", "Main:1", "Final:0");
        Assert.Equal(["1", "1.1", "1.2", "2", "2.1", "2.1.1", "2.2", "3"], WbsNumbering.Compute(s.Tasks));
    }

    [Fact]
    public void Normalize_repairs_levels_and_kinds()
    {
        var s = new Sheet();
        s.Tasks.Add(T("a", 2));
        s.Tasks.Add(T("b", 5));
        s.Tasks.Add(T("c", 1));
        OutlineOperations.Normalize(s);
        Assert.Equal("a:0 | b:1 | c:1", Dump(s));
        Assert.Equal(TaskKind.Section, s.Tasks[0].Kind);
    }

    [Fact]
    public void Milestones_cannot_have_children()
    {
        var s = new Sheet();
        s.Tasks.Add(T("m", 0, TaskKind.Milestone));
        s.Tasks.Add(T("x", 1));
        OutlineOperations.Normalize(s);
        Assert.Equal("m:0 | x:0", Dump(s));
    }

    [Fact]
    public void Indent_makes_previous_sibling_a_section()
    {
        var s = Outline("A:0", "B:0", "C:0");
        Assert.True(OutlineOperations.Indent(s, [Id(s, "B"), Id(s, "C")]));
        Assert.Equal("A:0 | B:1 | C:1", Dump(s));
        Assert.Equal(TaskKind.Section, s.Tasks[0].Kind);
    }

    [Fact]
    public void Indent_first_row_is_noop()
    {
        var s = Outline("A:0", "B:0");
        Assert.False(OutlineOperations.Indent(s, [Id(s, "A")]));
    }

    [Fact]
    public void Indent_under_milestone_is_refused()
    {
        var s = Outline("M:0:m", "B:0");
        Assert.False(OutlineOperations.Indent(s, [Id(s, "B")]));
        Assert.Equal("M:0 | B:0", Dump(s));
    }

    [Fact]
    public void Indent_moves_whole_block()
    {
        var s = Outline("A:0", "B:0", "B1:1", "B2:1");
        OutlineOperations.Indent(s, [Id(s, "B")]);
        Assert.Equal("A:0 | B:1 | B1:2 | B2:2", Dump(s));
    }

    [Fact]
    public void Outdent_last_child_stays_in_place()
    {
        var s = Outline("A:0", "a1:1", "a2:1");
        OutlineOperations.Outdent(s, [Id(s, "a2")]);
        Assert.Equal("A:0 | a1:1 | a2:0", Dump(s));
    }

    [Fact]
    public void Outdent_middle_child_moves_after_parent()
    {
        var s = Outline("A:0", "a1:1", "a2:1", "a3:1", "B:0");
        OutlineOperations.Outdent(s, [Id(s, "a2")]);
        Assert.Equal("A:0 | a1:1 | a3:1 | a2:0 | B:0", Dump(s));
    }

    [Fact]
    public void Outdent_multiple_keeps_order()
    {
        var s = Outline("A:0", "a1:1", "a2:1", "a3:1", "a4:1");
        OutlineOperations.Outdent(s, [Id(s, "a2"), Id(s, "a3")]);
        Assert.Equal("A:0 | a1:1 | a4:1 | a2:0 | a3:0", Dump(s));
    }

    [Fact]
    public void Move_up_and_down_within_parent()
    {
        var s = Outline("A:0", "a1:1", "a2:1", "B:0", "b1:1");
        OutlineOperations.MoveUp(s, [Id(s, "a2")]);
        Assert.Equal("A:0 | a2:1 | a1:1 | B:0 | b1:1", Dump(s));
        OutlineOperations.MoveDown(s, [Id(s, "A")]);
        Assert.Equal("B:0 | b1:1 | A:0 | a2:1 | a1:1", Dump(s));
        Assert.False(OutlineOperations.MoveUp(s, [Id(s, "B")]));
    }

    [Theory]
    [InlineData(DropPosition.Before, "A:0 | a1:1 | B:0 | b2:1 | b1:1")]
    [InlineData(DropPosition.After, "A:0 | a1:1 | B:0 | b1:1 | b2:1")]
    [InlineData(DropPosition.Inside, "A:0 | a1:1 | B:0 | b1:1 | b2:2")]
    public void Move_to_other_section(DropPosition pos, string expected)
    {
        var s = Outline("A:0", "a1:1", "b2:1", "B:0", "b1:1");
        Assert.True(OutlineOperations.Move(s, [Id(s, "b2")], Id(s, "b1"), pos));
        Assert.Equal(expected, Dump(s));
    }

    [Fact]
    public void Move_block_keeps_structure()
    {
        var s = Outline("A:0", "a1:1", "a11:2", "B:0");
        OutlineOperations.Move(s, [Id(s, "a1")], Id(s, "B"), DropPosition.Inside);
        Assert.Equal("A:0 | B:0 | a1:1 | a11:2", Dump(s));
    }

    [Fact]
    public void Cannot_move_into_own_descendant()
    {
        var s = Outline("A:0", "a1:1");
        Assert.False(OutlineOperations.CanMove(s, [Id(s, "A")], Id(s, "a1"), DropPosition.Inside));
        Assert.False(OutlineOperations.Move(s, [Id(s, "A")], Id(s, "a1"), DropPosition.After));
    }

    [Fact]
    public void Delete_removes_descendants_and_links()
    {
        var s = Outline("A:0", "a1:1", "B:0");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "a1"), SuccessorId = Id(s, "B") });
        OutlineOperations.Delete(s, [Id(s, "A")]);
        Assert.Equal("B:0", Dump(s));
        Assert.Empty(s.Dependencies);
    }

    [Fact]
    public void Duplicate_copies_block_with_internal_links()
    {
        var s = Outline("A:0", "a1:1", "a2:1", "B:0");
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "a1"), SuccessorId = Id(s, "a2") });
        s.Dependencies.Add(new Dependency { PredecessorId = Id(s, "a2"), SuccessorId = Id(s, "B") });
        var newIds = OutlineOperations.Duplicate(s, [Id(s, "A")]);
        Assert.Equal("A:0 | a1:1 | a2:1 | A (copy):0 | a1:1 | a2:1 | B:0", Dump(s));
        Assert.Single(newIds);
        Assert.Equal(3, s.Dependencies.Count); // internal link duplicated, external one not
        Assert.Equal(7, s.Tasks.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void Copy_paste_after_target_at_its_level()
    {
        var s = Outline("A:0", "a1:1", "B:0", "b1:1");
        var data = OutlineOperations.Copy(s, [Id(s, "A")]);
        var ids = OutlineOperations.Paste(s, data, Id(s, "b1"));
        Assert.Equal(2, ids.Count);
        Assert.Equal("A:0 | a1:1 | B:0 | b1:1 | A:1 | a1:2", Dump(s));
        Assert.Equal(TaskKind.Section, s.Tasks[4].Kind);
    }

    [Fact]
    public void Selection_roots_skip_descendants()
    {
        var s = Outline("A:0", "a1:1", "B:0");
        var roots = OutlineOperations.SelectionRoots(s.Tasks, [Id(s, "a1"), Id(s, "A"), Id(s, "B")]);
        Assert.Equal([0, 2], roots);
    }

    [Fact]
    public void Visible_indices_respect_collapse()
    {
        var s = Outline("A:0", "a1:1", "a11:2", "B:0");
        s.Tasks[0].IsCollapsed = true;
        Assert.Equal([0, 3], OutlineOperations.VisibleIndices(s.Tasks));
    }

    [Fact]
    public void Sort_whole_sheet_by_name_keeps_blocks_together()
    {
        var s = Outline("C:0", "c2:1", "c1:1", "A:0", "B:0");
        OutlineOperations.SortChildren(s, [], GanttStudio.Core.Model.TaskSortKey.Name);
        Assert.Equal("A:0 | B:0 | C:0 | c1:1 | c2:1", Dump(s));
    }

    [Fact]
    public void Add_child_appends_after_existing_children()
    {
        var s = Outline("A:0", "a1:1", "B:0");
        OutlineOperations.AddChild(s, Id(s, "A"), T("a2"));
        Assert.Equal("A:0 | a1:1 | a2:1 | B:0", Dump(s));
        Assert.Throws<InvalidOperationException>(() => OutlineOperations.AddChild(s, Guid.NewGuid(), T("x")));
    }
}
