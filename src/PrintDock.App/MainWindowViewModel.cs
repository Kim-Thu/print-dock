using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Threading;
using PrintDock.Application.Diagnostics;
using PrintDock.Application.Observability;
using PrintDock.Application.Presentation;
using PrintDock.Core.Contracts;

namespace PrintDock.App;

public sealed record ResultRowView(string SimpleText, string TechnicalText);

public sealed record HypothesisRowView(
    string Title, string Explanation, string ConfidenceText, string? RecommendedAction);

/// <summary>
/// Diagnostic flow view model. The UI never calls OS APIs or shell directly;
/// it only drives <see cref="DiagnosticRunner"/> and renders structured
/// results. Repair plans are shown before any mutation (repairs arrive in
/// Phase 4; this flow is read-only).
/// </summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private readonly DiagnosticRunner _runner;
    private CancellationTokenSource? _cancellation;
    private DiagnosticRunOutcome? _outcome;
    private string _serverInput = string.Empty;
    private string _shareInput = string.Empty;
    private bool _showTechnical;
    private bool _isRunning;
    private string _stateText = "Sẵn sàng";
    private string _statusMessage = "Nhập máy chủ và tên chia sẻ máy in, rồi bấm Kiểm tra.";

    public MainWindowViewModel(DiagnosticRunner runner)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        RunCommand = new RelayCommand(() => _ = RunAsync(), () => CanRun);
        CancelCommand = new RelayCommand(() => _cancellation?.Cancel(), () => IsRunning);
        ExportCommand = new RelayCommand(() => _ = ExportAsync(), () => CanExport);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<ResultRowView> ResultRows { get; } = new();

    public ObservableCollection<HypothesisRowView> HypothesisRows { get; } = new();

    public ICommand RunCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand ExportCommand { get; }

    public string ServerInput
    {
        get => _serverInput;
        set => SetField(ref _serverInput, value);
    }

    public string ShareInput
    {
        get => _shareInput;
        set => SetField(ref _shareInput, value);
    }

    public bool ShowTechnical
    {
        get => _showTechnical;
        set => SetField(ref _showTechnical, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetField(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanRun));
                (RunCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (CancelCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanRun => !IsRunning;

    public bool CanExport => _outcome is not null && !IsRunning;

    public string StateText
    {
        get => _stateText;
        private set => SetField(ref _stateText, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetField(ref _statusMessage, value);
    }

    private async Task RunAsync()
    {
        _cancellation = new CancellationTokenSource();
        IsRunning = true;
        ResultRows.Clear();
        HypothesisRows.Clear();
        _outcome = null;
        OnPropertyChanged(nameof(CanExport));
        (ExportCommand as RelayCommand)?.RaiseCanExecuteChanged();
        StateText = "Đang kiểm tra…";
        StatusMessage = "Đang chẩn đoán (chỉ đọc). Có thể huỷ bất cứ lúc nào.";

        Progress<DiagnosticProgress> progress = new(update =>
        {
            if (update.Result is not null)
            {
                ResultRow row = ResultRow.From(update.Result);
                Dispatcher.UIThread.Post(() =>
                    ResultRows.Add(new ResultRowView(row.SimpleText, row.TechnicalText)));
            }
        });

        try
        {
            DiagnosticRunOutcome outcome = await _runner.RunSmbAsync(
                ServerInput, ShareInput, progress, _cancellation.Token);
            _outcome = outcome;
            foreach (Hypothesis hypothesis in outcome.Session.Hypotheses)
            {
                HypothesisRow row = HypothesisRow.From(hypothesis);
                HypothesisRows.Add(new HypothesisRowView(
                    row.Title,
                    row.Explanation,
                    $"Độ tin cậy: {row.ConfidenceText}",
                    row.RecommendedAction));
            }

            bool partial = outcome.Session.Results.Any(
                r => r.Status is DiagnosticStatus.Fail or DiagnosticStatus.Warning);
            StateText = outcome.InputError is not null
                ? "Dữ liệu chưa hợp lệ"
                : partial ? "Hoàn thành — có vấn đề cần xử lý" : "Hoàn thành";
            StatusMessage = outcome.InputError
                ?? "Chẩn đoán xong. Chưa có thay đổi nào được thực hiện trên máy.";
        }
        catch (OperationCanceledException)
        {
            StateText = "Đã huỷ";
            StatusMessage = "Đã huỷ chẩn đoán. Chưa có thay đổi nào được thực hiện.";
        }
        finally
        {
            IsRunning = false;
            _cancellation.Dispose();
            _cancellation = null;
            OnPropertyChanged(nameof(CanExport));
            (ExportCommand as RelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    private async Task ExportAsync()
    {
        if (_outcome is null)
        {
            return;
        }

        SupportReport report = new(
            typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString() ?? "0.1.0",
            System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            _outcome.Session.Platform,
            $@"\\{ServerInput.Trim()}\{ShareInput.Trim()}",
            _outcome.Session,
            null,
            _outcome.Events,
            DateTimeOffset.UtcNow);
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PrintDock");
        Directory.CreateDirectory(directory);
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string jsonPath = Path.Combine(directory, $"printdock-report-{stamp}.json");
        string markdownPath = Path.Combine(directory, $"printdock-report-{stamp}.md");
        await File.WriteAllTextAsync(jsonPath, SupportReportExporter.ToJson(report));
        await File.WriteAllTextAsync(markdownPath, SupportReportExporter.ToMarkdown(report));
        StatusMessage = $"Đã xuất báo cáo: {markdownPath}";
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private sealed class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => _canExecute();

        public void Execute(object? parameter) => _execute();

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
