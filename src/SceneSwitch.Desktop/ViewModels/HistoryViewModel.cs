using System.Collections.ObjectModel;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>Row projection of one <see cref="TransitionHistoryEntry"/> for the history DataGrid.</summary>
public sealed class HistoryRowViewModel
{
    public HistoryRowViewModel(TransitionHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Entry = entry;
    }

    public TransitionHistoryEntry Entry { get; }

    public string TimestampText => Entry.Timestamp?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "（无时间戳）";

    public string SceneId => Entry.SceneId;

    public string Outcome => DesktopChineseLabels.FormatOutcomeName(Entry.Outcome);

    public string DurationText => $"{Entry.DurationMs} ms";

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Entry.Mode.Length > 0)
            {
                parts.Add(DesktopChineseLabels.FormatMode(Entry.Mode));
            }

            if (Entry.Warnings.Count > 0)
            {
                parts.Add($"{Entry.Warnings.Count} 条告警");
            }

            if (Entry.Errors.Count > 0)
            {
                parts.Add($"{Entry.Errors.Count} 条错误");
            }

            parts.Add($"{Entry.Steps.Count} 个步骤");
            return string.Join(" · ", parts);
        }
    }

    public string StepsDetail => Entry.Steps.Count == 0
        ? "（无步骤）"
        : string.Join(Environment.NewLine, Entry.Steps.Select(s =>
            $"[{s.Order}] {DesktopChineseLabels.FormatActionId(s.ActionId)}（{DesktopChineseLabels.FormatPhaseName(s.Phase)}）→ {DesktopChineseLabels.FormatDecision(s.Decision)}: {s.Message}"));

    public string WarningsDetail => Entry.Warnings.Count == 0
        ? "（无）"
        : string.Join(Environment.NewLine, Entry.Warnings.Select(w => $"- {w}"));

    public string ErrorsDetail => Entry.Errors.Count == 0
        ? "（无）"
        : string.Join(Environment.NewLine, Entry.Errors.Select(e => $"- {e}"));
}

/// <summary>ViewModel for the transition history page: filtering, malformed-line warning, and detail pane.</summary>
public sealed class HistoryViewModel : ObservableObject
{
    public const string AllFilter = "（全部）";

    private readonly MainViewModel _main;
    private readonly DesktopAppServices _services;
    private TransitionHistoryReadResult? _lastResult;
    private string _selectedOutcomeFilter = AllFilter;
    private string _selectedSceneFilter = AllFilter;
    private HistoryRowViewModel? _selectedRow;
    private string _malformedWarning = string.Empty;
    private bool _hasMalformedWarning;
    private string _statusMessage = string.Empty;
    private bool _isBusy;
    private string _logPath = string.Empty;

    public HistoryViewModel(MainViewModel main, DesktopAppServices services)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(services);
        _main = main;
        _services = services;
        _logPath = services.LogPath;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
    }

    public ObservableCollection<HistoryRowViewModel> Rows { get; } = [];

    public ObservableCollection<string> OutcomeFilters { get; } = [AllFilter];

    public ObservableCollection<string> SceneFilters { get; } = [AllFilter];

    public AsyncRelayCommand RefreshCommand { get; }

    public string SelectedOutcomeFilter
    {
        get => _selectedOutcomeFilter;
        set
        {
            if (SetProperty(ref _selectedOutcomeFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    public string SelectedSceneFilter
    {
        get => _selectedSceneFilter;
        set
        {
            if (SetProperty(ref _selectedSceneFilter, value))
            {
                ApplyFilters();
            }
        }
    }

    public HistoryRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelectedRow));
                OnPropertyChanged(nameof(SelectedStepsDetail));
                OnPropertyChanged(nameof(SelectedWarningsDetail));
                OnPropertyChanged(nameof(SelectedErrorsDetail));
            }
        }
    }

    public bool HasSelectedRow => SelectedRow is not null;

    public string SelectedStepsDetail => SelectedRow?.StepsDetail ?? string.Empty;

    public string SelectedWarningsDetail => SelectedRow?.WarningsDetail ?? string.Empty;

    public string SelectedErrorsDetail => SelectedRow?.ErrorsDetail ?? string.Empty;

    public string MalformedWarning { get => _malformedWarning; private set => SetProperty(ref _malformedWarning, value); }

    public bool HasMalformedWarning { get => _hasMalformedWarning; private set => SetProperty(ref _hasMalformedWarning, value); }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public string LogPath { get => _logPath; private set => SetProperty(ref _logPath, value); }

    /// <summary>Reads the JSONL history log and rebuilds the filter options and rows.</summary>
    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var result = await _services.HistoryReader.ReadAsync().ConfigureAwait(true);
            _lastResult = result;
            LogPath = result.LogPath;

            var outcomes = new HashSet<string>(StringComparer.Ordinal);
            var scenes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in result.Entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.Outcome))
                {
                    outcomes.Add(entry.Outcome);
                }

                if (!string.IsNullOrWhiteSpace(entry.SceneId))
                {
                    scenes.Add(entry.SceneId);
                }
            }

            RebuildFilter(OutcomeFilters, ref _selectedOutcomeFilter, outcomes);
            RebuildFilter(SceneFilters, ref _selectedSceneFilter, scenes);
            OnPropertyChanged(nameof(SelectedOutcomeFilter));
            OnPropertyChanged(nameof(SelectedSceneFilter));

            if (result.MalformedLineCount > 0)
            {
                var errors = result.ParseErrors.Count > 0
                    ? " " + string.Join("; ", result.ParseErrors)
                    : string.Empty;
                MalformedWarning = $"已跳过 {result.MalformedLineCount} 行损坏的 JSONL 记录（其余记录已正常加载）。{errors}";
                HasMalformedWarning = true;
            }
            else
            {
                MalformedWarning = string.Empty;
                HasMalformedWarning = false;
            }

            ApplyFilters();
            StatusMessage = result.FileExists
                ? $"共 {result.Entries.Count} 条切换记录。"
                : $"日志文件尚不存在: {result.LogPath}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"读取历史失败: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    private void ApplyFilters()
    {
        Rows.Clear();
        if (_lastResult is null)
        {
            return;
        }

        foreach (var entry in _lastResult.Entries)
        {
            if (_selectedOutcomeFilter != AllFilter &&
                !string.Equals(entry.Outcome, _selectedOutcomeFilter, StringComparison.Ordinal))
            {
                continue;
            }

            if (_selectedSceneFilter != AllFilter &&
                !string.Equals(entry.SceneId, _selectedSceneFilter, StringComparison.Ordinal))
            {
                continue;
            }

            Rows.Add(new HistoryRowViewModel(entry));
        }

        if (Rows.Count > 0)
        {
            SelectedRow = Rows[0];
        }
        else
        {
            SelectedRow = null;
        }
    }

    private static void RebuildFilter(ObservableCollection<string> target, ref string selected, IEnumerable<string> values)
    {
        target.Clear();
        target.Add(AllFilter);
        foreach (var value in values.OrderBy(v => v, StringComparer.Ordinal))
        {
            target.Add(value);
        }

        if (!target.Contains(selected))
        {
            selected = AllFilter;
        }
    }
}
