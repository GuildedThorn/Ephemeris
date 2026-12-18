using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Celestial.Ephemeris;

internal sealed partial class ProjectSystemView : Control
{
    private readonly Dictionary<string, Vector2> _positions =
        new(StringComparer.Ordinal);
    private ProjectSystem? _system;
    private string? _selected;
    private float _pulsePhase;

    public event Action<string>? BodySelected;

    public ProjectSystemView()
    {
        CustomMinimumSize = new Vector2(420, 380);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Stop;
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta)
    {
        if (_system?.ActivePulse.Count is not > 0)
            return;
        _pulsePhase = (_pulsePhase + (float)delta * 0.35f) % MathF.Tau;
        QueueRedraw();
    }

    public void SetSystem(ProjectSystem? system)
    {
        _system = system;
        _selected = null;
        QueueRedraw();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton
            {
                Pressed: true,
                ButtonIndex: MouseButton.Left,
            } click)
            return;
        string? nearest = null;
        float distance = 20;
        foreach ((string id, Vector2 position) in _positions)
        {
            float candidate = click.Position.DistanceTo(position);
            if (candidate >= distance)
                continue;
            nearest = id;
            distance = candidate;
        }
        if (nearest == null)
            return;
        _selected = nearest;
        QueueRedraw();
        BodySelected?.Invoke(nearest);
        AcceptEvent();
    }

    public override void _Draw()
    {
        _positions.Clear();
        ProjectSystem? system = _system;
        if (system == null)
            return;
        Vector2 center = Size / 2;
        float extent = MathF.Min(Size.X, Size.Y);
        float firstOrbit = MathF.Max(62, extent * 0.18f);
        float orbitGap = MathF.Max(44, extent * 0.105f);

        ProjectBody[] goals = system.Bodies
            .Where(body => Is(body.Kind, "goal"))
            .ToArray();
        ProjectBody[] milestones = system.Bodies
            .Where(body => Is(body.Kind, "milestone"))
            .ToArray();
        ProjectBody[] tasks = system.Bodies
            .Where(body => Is(body.Kind, "task"))
            .ToArray();
        ProjectBody[] satellites = system.Bodies
            .Where(body => !Is(body.Kind, "goal")
                && !Is(body.Kind, "milestone")
                && !Is(body.Kind, "task"))
            .ToArray();

        int orbitCount = Math.Max(2, milestones.Length + 1);
        for (int index = 0; index < orbitCount; index++)
            DrawArc(
                center,
                firstOrbit + index * orbitGap,
                0,
                MathF.Tau,
                96,
                new Color("#27334d"),
                1,
                true);

        if (goals.Length == 0)
            _positions["project"] = center;
        for (int index = 0; index < goals.Length; index++)
            _positions[goals[index].Id] = center
                + Polar(12, Angle(index, goals.Length));
        for (int index = 0; index < milestones.Length; index++)
            _positions[milestones[index].Id] = center
                + Polar(
                    firstOrbit + index * orbitGap,
                    StableAngle(milestones[index].Id));
        for (int index = 0; index < tasks.Length; index++)
        {
            ProjectBody task = tasks[index];
            if (task.ParentId != null
                && _positions.TryGetValue(task.ParentId, out Vector2 parent))
                _positions[task.Id] = parent
                    + Polar(28 + index % 3 * 7, StableAngle(task.Id));
            else
                _positions[task.Id] = center
                    + Polar(
                        firstOrbit + (index % orbitCount) * orbitGap,
                        StableAngle(task.Id));
        }
        float outer = firstOrbit + orbitCount * orbitGap;
        for (int index = 0; index < satellites.Length; index++)
            _positions[satellites[index].Id] = center
                + Polar(outer, Angle(index, satellites.Length));

        foreach (ProjectPath path in system.Paths)
            if (_positions.TryGetValue(path.FromId, out Vector2 from)
                && _positions.TryGetValue(path.ToId, out Vector2 to))
                DrawLine(
                    from,
                    to,
                    Is(path.Kind, "blocks")
                        ? new Color("#fb7185")
                        : new Color("#53617d"),
                    Is(path.Kind, "blocks") ? 2 : 1,
                    true);

        DrawCircle(center, 18, new Color("#818cf8"));
        DrawCircle(center, 10, new Color("#67e8f9"));
        foreach (ProjectBody body in system.Bodies)
        {
            if (!_positions.TryGetValue(body.Id, out Vector2 position))
                continue;
            float radius = Is(body.Kind, "milestone") ? 9
                : Is(body.Kind, "goal") ? 13
                : Is(body.Kind, "task") ? 5
                : 7;
            Color color = ColorFor(body.Kind);
            DrawCircle(position, radius, color);
            if (Is(body.Kind, "blocker"))
                DrawArc(
                    position + new Vector2(radius * 0.35f, 0),
                    radius,
                    -MathF.PI / 2,
                    MathF.PI / 2,
                    20,
                    new Color("#080b14"),
                    radius,
                    true);
            if (body.Id == _selected)
                DrawArc(
                    position,
                    radius + 5,
                    0,
                    MathF.Tau,
                    28,
                    new Color("#ffffff"),
                    1.5f,
                    true);
        }

        for (int index = 0; index < system.ActiveAgents.Count; index++)
        {
            Vector2 position = center + Polar(
                outer + 18,
                Angle(index, system.ActiveAgents.Count));
            Vector2[] craft =
            [
                position + new Vector2(0, -7),
                position + new Vector2(-5, 5),
                position + new Vector2(5, 5),
            ];
            DrawColoredPolygon(craft, new Color("#f8fafc"));
        }

        for (int index = 0; index < system.ActivePulse.Count; index++)
        {
            PulseActivity pulse = system.ActivePulse[index];
            Vector2 position = center + Polar(
                outer + 28,
                StableAngle(pulse.Id) + _pulsePhase + index * 0.4f);
            if (pulse.WorkItemId != null
                && _positions.TryGetValue(pulse.WorkItemId, out Vector2 target))
            {
                DrawDashedLine(position, target, new Color("#22d3ee88"), 1.25f, 7, true);
                DrawArc(target, 10, 0, MathF.Tau, 24, new Color("#22d3ee"), 1.5f, true);
            }
            Vector2 direction = position.DirectionTo(center);
            Vector2 side = direction.Orthogonal();
            Vector2[] craft =
            [
                position + direction * 9,
                position - direction * 6 + side * 5,
                position - direction * 3,
                position - direction * 6 - side * 5,
            ];
            DrawColoredPolygon(craft, Is(pulse.Status, "paused")
                ? new Color("#64748b") : new Color("#22d3ee"));
            DrawCircle(position, 2.5f, new Color("#ecfeff"));
        }
    }

    private static bool Is(string value, string expected) =>
        string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    private static Vector2 Polar(float radius, float angle) =>
        new(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);

    private static float Angle(int index, int count) =>
        count <= 0 ? 0 : MathF.Tau * index / count - MathF.PI / 2;

    private static float StableAngle(string value)
    {
        uint hash = 2166136261;
        foreach (char character in value)
            hash = (hash ^ character) * 16777619;
        return hash / (float)uint.MaxValue * MathF.Tau;
    }

    private static Color ColorFor(string kind) => kind.ToLowerInvariant() switch
    {
        "goal" => new Color("#818cf8"),
        "milestone" => new Color("#38bdf8"),
        "task" => new Color("#67e8f9"),
        "decision" => new Color("#fbbf24"),
        "risk" => new Color("#fb923c"),
        "blocker" => new Color("#fb7185"),
        "artifact" => new Color("#a78bfa"),
        _ => new Color("#94a3b8"),
    };
}
