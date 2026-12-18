using Godot;
using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Celestial.Ephemeris;

internal sealed partial class EphemerisSurface : VBoxContainer
{
    private readonly EphemerisClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private Task<EphemerisSnapshot>? _snapshotTask;
    private Task<ProjectGraph>? _graphTask;
    private EphemerisSnapshot? _snapshot;
    private ProjectGraph? _graph;
    private ProjectSystem? _current;
    private OptionButton? _projects;
    private Label? _status;
    private Label? _projectTitle;
    private Label? _metrics;
    private ProjectSystemView? _systemView;
    private TextEdit? _detail;
    private double _refreshIn;

    public EphemerisSurface(EphemerisClient client)
    {
        _client = client;
        AddThemeConstantOverride("separation", 8);
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready()
    {
        var heading = new HBoxContainer();
        heading.AddThemeConstantOverride("separation", 8);
        AddChild(heading);
        var identity = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        heading.AddChild(identity);
        var title = new Label { Text = "EPHEMERIS" };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", new Color("#67e8f9"));
        identity.AddChild(title);
        _status = new Label { Text = "Connecting to project memory…" };
        _status.AddThemeFontSizeOverride("font_size", 11);
        _status.AddThemeColorOverride("font_color", new Color("#94a3b8"));
        identity.AddChild(_status);
        var refresh = new Button { Text = "Refresh" };
        refresh.Pressed += RequestSnapshot;
        heading.AddChild(refresh);

        _projects = new OptionButton
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _projects.ItemSelected += SelectProject;
        AddChild(_projects);

        _projectTitle = new Label { Text = "Project systems" };
        _projectTitle.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_projectTitle);
        _metrics = new Label();
        _metrics.AddThemeColorOverride("font_color", new Color("#94a3b8"));
        AddChild(_metrics);

        var split = new HSplitContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        AddChild(split);
        _systemView = new ProjectSystemView();
        _systemView.BodySelected += SelectBody;
        split.AddChild(_systemView);
        _detail = new TextEdit
        {
            Editable = false,
            WrapMode = TextEdit.LineWrappingMode.Boundary,
            CustomMinimumSize = new Vector2(300, 360),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            Text = "Select a project body to inspect its state and provenance.",
        };
        split.AddChild(_detail);
        RequestSnapshot();
    }

    public override void _Process(double delta)
    {
        _refreshIn -= delta;
        if (_refreshIn <= 0 && _snapshotTask == null)
            RequestSnapshot();

        if (_snapshotTask is { IsCompleted: true } snapshotTask)
        {
            _snapshotTask = null;
            try
            {
                ApplySnapshot(snapshotTask.GetAwaiter().GetResult());
            }
            catch (Exception exception)
            {
                SetStatus("Ephemeris unavailable: "
                    + exception.GetBaseException().Message);
            }
        }
        if (_graphTask is { IsCompleted: true } graphTask)
        {
            _graphTask = null;
            try
            {
                _graph = graphTask.GetAwaiter().GetResult();
                ShowProjectDetail();
            }
            catch (Exception exception)
            {
                SetStatus("Project evidence unavailable: "
                    + exception.GetBaseException().Message);
            }
        }
    }

    public override void _ExitTree()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    private void RequestSnapshot()
    {
        if (_snapshotTask != null || _lifetime.IsCancellationRequested)
            return;
        SetStatus("Synchronizing project systems…");
        _snapshotTask = _client.SnapshotAsync(_lifetime.Token);
        _refreshIn = 15;
    }

    private void ApplySnapshot(EphemerisSnapshot snapshot)
    {
        string? selectedId = _current?.Project.Id;
        _snapshot = snapshot;
        _projects?.Clear();
        int selectedIndex = 0;
        for (int index = 0; index < snapshot.Systems.Count; index++)
        {
            ProjectSystem system = snapshot.Systems[index];
            _projects?.AddItem(system.Project.Name);
            if (system.Project.Id == selectedId)
                selectedIndex = index;
        }
        if (snapshot.Systems.Count == 0)
        {
            _current = null;
            _systemView?.SetSystem(null);
            if (_projectTitle != null)
                _projectTitle.Text = "No project systems";
            if (_metrics != null)
                _metrics.Text = "Run Ephemeris indexing to populate Celestial.";
            SetStatus("Connected · no indexed projects");
            return;
        }
        _projects?.Select(selectedIndex);
        SelectProject(selectedIndex);
        SetStatus(
            $"Connected · revision {snapshot.Revision} · "
            + $"{snapshot.Systems.Count} systems");
    }

    private void SelectProject(long index)
    {
        if (_snapshot == null
            || index < 0
            || index >= _snapshot.Systems.Count)
            return;
        _current = _snapshot.Systems[(int)index];
        _graph = null;
        _systemView?.SetSystem(_current);
        if (_projectTitle != null)
            _projectTitle.Text = _current.Project.Name;
        if (_metrics != null)
            _metrics.Text =
                $"{_current.Project.Health}  •  "
                + $"{_current.Metrics.Progress}% complete  •  "
                + $"{_current.Metrics.OpenTasks} open  •  "
                + $"{_current.Metrics.Blockers} blocked  •  "
                + $"{_current.Metrics.Evidence} evidence";
        ShowProjectDetail();
        _graphTask = _client.ProjectAsync(
            _current.Project.Id,
            _lifetime.Token);
    }

    private void ShowProjectDetail()
    {
        if (_detail == null || _current == null)
            return;
        var text = new StringBuilder();
        text.AppendLine(_current.Project.Name.ToUpperInvariant());
        text.AppendLine(new string('─', 38));
        text.AppendLine(_current.Project.Summary);
        text.AppendLine();
        text.AppendLine(
            $"STATE  {_current.Project.Status} / {_current.Project.Health}");
        if (!string.IsNullOrWhiteSpace(_current.Project.Branch))
            text.AppendLine($"BRANCH {_current.Project.Branch}");
        text.AppendLine();
        PulseActivity? pulse = _current.ActivePulse.FirstOrDefault();
        if (pulse != null)
        {
            TimeSpan remaining = pulse.TargetEndAt - DateTimeOffset.Now;
            text.AppendLine("PULSE MISSION");
            text.AppendLine(pulse.Title);
            text.AppendLine(
                $"{pulse.Status.ToUpperInvariant()}  •  {pulse.Mode}  •  "
                + (remaining > TimeSpan.Zero
                    ? $"{Math.Ceiling(remaining.TotalMinutes)}m remaining"
                    : $"{Math.Ceiling(-remaining.TotalMinutes)}m overtime"));
            text.AppendLine();
        }
        ProjectBody? next = _current.Bodies
            .Where(body => Is(body.Kind, "task")
                && !Is(body.Status, "done")
                && !Is(body.Status, "dropped"))
            .OrderByDescending(body => body.Status == "inProgress")
            .ThenByDescending(body => body.Priority)
            .FirstOrDefault();
        text.AppendLine("SUGGESTED NEXT ACTION");
        text.AppendLine(next?.Title ?? "No executable task surfaced.");
        if (_graph != null)
        {
            ProjectBody[] decisions = _graph.Nodes
                .Where(body => Is(body.Kind, "decision"))
                .Take(4)
                .ToArray();
            text.AppendLine();
            text.AppendLine("RECENT DECISIONS");
            foreach (ProjectBody decision in decisions)
                text.AppendLine("• " + decision.Title);
            text.AppendLine();
            text.AppendLine("EVIDENCE");
            foreach (ProjectEvidence evidence in _graph.Evidence.Take(8))
                text.AppendLine(
                    $"• [{evidence.Kind}] {evidence.Title}\n  "
                    + evidence.SourceUri);
        }
        else
        {
            text.AppendLine();
            text.AppendLine("Loading evidence ledger…");
        }
        _detail.Text = text.ToString();
    }

    private void SelectBody(string bodyId)
    {
        if (_detail == null || _current == null)
            return;
        ProjectBody? body = _graph?.Nodes.FirstOrDefault(
                candidate => candidate.Id == bodyId)
            ?? _current.Bodies.FirstOrDefault(
                candidate => candidate.Id == bodyId);
        if (body == null)
            return;
        var text = new StringBuilder();
        text.AppendLine(body.Kind.ToUpperInvariant());
        text.AppendLine(new string('─', 38));
        text.AppendLine(body.Title);
        text.AppendLine();
        text.AppendLine($"STATUS    {body.Status}");
        text.AppendLine($"PRIORITY  {body.Priority}");
        text.AppendLine($"PROGRESS  {body.Progress}%");
        if (body.DueAt != null)
            text.AppendLine($"DUE       {body.DueAt:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(body.SourceUri))
        {
            text.AppendLine();
            text.AppendLine("PROVENANCE");
            text.AppendLine(body.SourceUri
                + (body.SourceLine == null ? "" : $":{body.SourceLine}"));
        }
        if (_graph != null)
        {
            ProjectPath[] related = _graph.Edges
                .Where(path => path.FromId == body.Id || path.ToId == body.Id)
                .Take(8)
                .ToArray();
            if (related.Length > 0)
            {
                text.AppendLine();
                text.AppendLine("FLIGHT PATHS");
                foreach (ProjectPath path in related)
                    text.AppendLine(
                        $"• {path.Kind}: {path.FromId[..Math.Min(8, path.FromId.Length)]}"
                        + $" → {path.ToId[..Math.Min(8, path.ToId.Length)]}");
            }
        }
        _detail.Text = text.ToString();
    }

    private void SetStatus(string value)
    {
        if (_status != null)
            _status.Text = value;
    }

    private static bool Is(string value, string expected) =>
        string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);
}
