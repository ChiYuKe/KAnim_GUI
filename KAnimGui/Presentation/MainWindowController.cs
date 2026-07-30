using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using KAnimGui.Application.Conversion;
using KAnimGui.Application.Platform;
using KAnimGui.Core;
using KAnimGui.Presentation.Conversion;
using KAnimGui.Presentation.Preview;
using KAnimGui.Windows;
using MaterialDesignThemes.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Ookii.Dialogs.Wpf;

namespace KAnimGui.Presentation;

/// <summary>
/// Coordinates the main workbench without putting conversion, navigation, or file
/// workflow policy in the WPF window code-behind.
/// </summary>
public sealed class MainWindowController : IDisposable
{
    private readonly Window owner;
    private readonly FrameworkElement root;
    private readonly IServiceProvider serviceProvider;
    private readonly ConversionWorkspaceViewModel conversionViewModel;
    private readonly IKseExecutableLocator executableLocator;
    private readonly IFileSystemGateway fileSystem;
    private readonly IExternalLauncher externalLauncher;
    private readonly TextBox pngPath;
    private readonly TextBox animPath;
    private readonly TextBox buildPath;
    private readonly TextBox scmlPath;
    private readonly TextBox outputDirectory;
    private readonly TextBox scmlOutputDirectory;
    private readonly TabControl mainTabs;
    private readonly TabItem kanimTab;
    private readonly TabItem scmlTab;
    private readonly TextBox kanimLog;
    private readonly TextBox scmlLog;
    private readonly TextBlock statusText;
    private readonly Button pinButton;
    private readonly Image kanimSummaryPreviewImage;
    private readonly StackPanel kanimSummaryPreviewPlaceholder;
    private readonly Image scmlSummaryPreviewImage;
    private readonly StackPanel scmlSummaryPreviewPlaceholder;

    public MainWindowController(
        Window owner,
        FrameworkElement root,
        IServiceProvider serviceProvider,
        IFileSystemGateway fileSystem,
        IExternalLauncher externalLauncher)
    {
        this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
        this.root = root ?? throw new ArgumentNullException(nameof(root));
        this.serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        this.fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        this.externalLauncher = externalLauncher ?? throw new ArgumentNullException(nameof(externalLauncher));
        executableLocator = serviceProvider.GetRequiredService<IKseExecutableLocator>();
        conversionViewModel = serviceProvider.GetRequiredService<ConversionWorkspaceViewModel>();
        conversionViewModel.ConfirmOverwriteRequested = ConfirmOverwrite;

        pngPath = Find<TextBox>("PngPathTextBox");
        animPath = Find<TextBox>("AnimPathTextBox");
        buildPath = Find<TextBox>("BuildPathTextBox");
        scmlPath = Find<TextBox>("ScmlPathTextBox");
        outputDirectory = Find<TextBox>("OutputDirTextBox");
        scmlOutputDirectory = Find<TextBox>("ScmlOutputDirTextBox");
        mainTabs = Find<TabControl>("MainTabControl");
        kanimTab = Find<TabItem>("KanimToScmlTab");
        scmlTab = Find<TabItem>("ScmlToKanimTab");
        kanimLog = Find<TextBox>("LogTextBox");
        scmlLog = Find<TextBox>("ScmlLogTextBox");
        statusText = Find<TextBlock>("StatusText");
        pinButton = Find<Button>("PinButton");
        kanimSummaryPreviewImage = Find<Image>("KanimSummaryPreviewImage");
        kanimSummaryPreviewPlaceholder = Find<StackPanel>("KanimSummaryPreviewPlaceholder");
        scmlSummaryPreviewImage = Find<Image>("ScmlSummaryPreviewImage");
        scmlSummaryPreviewPlaceholder = Find<StackPanel>("ScmlSummaryPreviewPlaceholder");

        root.DataContext = conversionViewModel;
        conversionViewModel.KanimLog.CollectionChanged += (_, _) =>
        {
            kanimLog.Text = conversionViewModel.KanimLogText;
            kanimLog.ScrollToEnd();
        };
        conversionViewModel.ScmlLog.CollectionChanged += (_, _) =>
        {
            scmlLog.Text = conversionViewModel.ScmlLogText;
            scmlLog.ScrollToEnd();
        };
        conversionViewModel.PropertyChanged += ConversionViewModel_PropertyChanged;
        conversionViewModel.ConversionSucceeded += TryOpenFolder;
        owner.PreviewDragOver += OnDragOver;
        owner.PreviewDrop += OnDrop;
        InitializeApplication();
    }

    public void NotifySettingsChanged()
    {
        conversionViewModel.EnableTxtToBytes = Properties.Default.EnableTxtToBytes;
        string? ksePath = executableLocator.FindExecutable();
        if (!string.IsNullOrEmpty(ksePath) && fileSystem.FileExists(ksePath))
        {
            conversionViewModel.AppendKanimMessage($"[配置] 已启用核心组件: {Path.GetFileName(ksePath)}");
            statusText.Text = "状态：就绪";
        }
        else
        {
            conversionViewModel.AppendKanimMessage("[配置] 未找到 kanimal-cli.exe；普通 KAnim ↔ SCML 转换将使用内置内核，高级 SCML 选项需要配置 kanimal-cli.exe。");
            statusText.Text = "状态：内置内核就绪";
        }
    }

    public void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        switch (button.Name)
        {
            case "BrowsePngButton": SelectSingleFile("PNG 文件|*.png", pngPath); break;
            case "BrowseAnimButton": SelectSingleFile(GetKanimFileFilter("Anim 文件", "_anim"), animPath); break;
            case "BrowseBuildButton": SelectSingleFile(GetKanimFileFilter("Build 文件", "_build"), buildPath); break;
            case "BrowseScmlButton": SelectSingleFile("SCML 文件|*.scml", scmlPath); break;
            case "BrowseOutputDirButton": SelectFolderPath(outputDirectory); break;
            case "BrowseScmlOutputDirButton": SelectFolderPath(scmlOutputDirectory); break;
        }
    }

    public async void BatchConvertButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new VistaFolderBrowserDialog
        {
            Description = "请选择包含 PNG、_anim.bytes、_build.bytes 的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (dialog.ShowDialog() != true || !EnsureOutputDirectoryReady(outputDirectory.Text))
        {
            return;
        }

        ConversionBatchResult? result = await conversionViewModel.ConvertKanimBatchAsync(dialog.SelectedPath);
        if (result == null)
        {
            ShowMessage(conversionViewModel.KanimStatus, "批量转换", PackIconKind.Information);
            return;
        }

        ShowBatchResult(result, "批量转换", conversionViewModel.KanimOutputDirectory, conversionViewModel.KanimLog);
    }

    public async void BatchConvertScmlButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "SCML 文件|*.scml" };
        if (dialog.ShowDialog() != true || dialog.FileNames.Length == 0 ||
            !EnsureOutputDirectoryReady(scmlOutputDirectory.Text))
        {
            return;
        }

        ConversionBatchResult? result = await conversionViewModel.ConvertScmlBatchAsync(dialog.FileNames);
        if (result == null)
        {
            ShowMessage(conversionViewModel.ScmlStatus, "批量转换", PackIconKind.Information);
            return;
        }

        ShowBatchResult(result, "批量转换", conversionViewModel.ScmlOutputDirectory, conversionViewModel.ScmlLog);
    }

    public void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "未知";
        ShowMessage(
            $"当前版本为：{version} \n具体可以前往git仓库了解\n\n界面内置 HarmonyOS Sans SC 字体。",
            "帮助",
            PackIconKind.Information);
    }

    public void GithubButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            externalLauncher.Open("https://github.com/ChiYuKe/KAnim_GUI/tree/master");
        }
        catch (Exception ex)
        {
            ShowMessage("无法打开网页：" + ex.Message, "打开失败", PackIconKind.AlertCircle);
        }
    }

    public void PinButton_Click(object sender, RoutedEventArgs e)
    {
        owner.Topmost = !owner.Topmost;
        string icon = owner.Topmost ? "PinOff" : "Pin";
        pinButton.Content = new PackIcon { Kind = (PackIconKind)Enum.Parse(typeof(PackIconKind), icon) };
        pinButton.ToolTip = owner.Topmost ? "取消置顶" : "窗口置顶";
    }

    public void LoadCurrentPreview(KAnimRenderWindow previewWorkspace)
    {
        if (!TryGetCurrentKanimFileSet(out string png, out string anim, out string build))
        {
            return;
        }

        try
        {
            if (previewWorkspace.HasLoadedFiles(png, build, anim))
            {
                statusText.Text = "状态：预览器已加载当前 KAnim";
                return;
            }

            previewWorkspace.OpenFiles(png, build, anim);
            conversionViewModel.AppendKanimMessage($"已在预览器打开: {Path.GetFileNameWithoutExtension(png)}");
            statusText.Text = "状态：预览器已加载当前 KAnim";
        }
        catch (Exception ex)
        {
            ShowMessage($"预览器加载失败：{ex.Message}", "预览失败", PackIconKind.AlertCircle);
        }
    }

    public bool PrepareOniResourceBridge() => EnsureOniResourceBridgeModInstalled();

    public void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        pngPath.Clear();
        animPath.Clear();
        buildPath.Clear();
        conversionViewModel.KanimOutputDirectory = ConversionOutputPathResolver.KanimToScmlDirectory;
        ClearKanimLog();
        statusText.Text = "已重置";
    }

    public void ScmlClearButton_Click(object sender, RoutedEventArgs e)
    {
        scmlPath.Clear();
        conversionViewModel.ScmlOutputDirectory = ConversionOutputPathResolver.ScmlToKanimDirectory;
        ClearScmlLog();
        statusText.Text = "已重置";
    }

    public void ClearKanimLog()
    {
        kanimLog.Clear();
        conversionViewModel.KanimLog.Clear();
    }

    public void ClearScmlLog()
    {
        scmlLog.Clear();
        conversionViewModel.ScmlLog.Clear();
    }

    public void Dispose()
    {
        owner.PreviewDragOver -= OnDragOver;
        owner.PreviewDrop -= OnDrop;
        conversionViewModel.PropertyChanged -= ConversionViewModel_PropertyChanged;
        conversionViewModel.ConversionSucceeded -= TryOpenFolder;
        conversionViewModel.Dispose();
    }

    private void InitializeApplication()
    {
        Properties.Default.Reload();
        conversionViewModel.EnableTxtToBytes = Properties.Default.EnableTxtToBytes;
        if (string.IsNullOrEmpty(executableLocator.FindExecutable()))
        {
            conversionViewModel.AppendKanimMessage("未找到 kanimal-cli.exe；普通 KAnim ↔ SCML 转换将使用内置内核，高级 SCML 选项需要配置 kanimal-cli.exe。");
            statusText.Text = "状态：内置内核就绪";
        }

        SetDefaultOutputDirectory();
        UpdateKanimSummaryPreview();
        UpdateScmlSummaryPreview();
        kanimLog.FontFamily = new System.Windows.Media.FontFamily("Consolas");
        kanimLog.FontSize = 12;
    }

    private void ConversionViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ConversionWorkspaceViewModel.PngPath)
            or nameof(ConversionWorkspaceViewModel.AnimPath)
            or nameof(ConversionWorkspaceViewModel.BuildPath))
        {
            UpdateKanimSummaryPreview();
        }

        if (args.PropertyName == nameof(ConversionWorkspaceViewModel.ScmlPath))
        {
            UpdateScmlSummaryPreview();
        }

        if (args.PropertyName is nameof(ConversionWorkspaceViewModel.KanimStatus) or nameof(ConversionWorkspaceViewModel.ScmlStatus))
        {
            statusText.Text = args.PropertyName == nameof(ConversionWorkspaceViewModel.KanimStatus)
                ? conversionViewModel.KanimStatus
                : conversionViewModel.ScmlStatus;
        }
    }

    private void UpdateKanimSummaryPreview()
    {
        string path = conversionViewModel.PngPath?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !fileSystem.FileExists(path))
        {
            SetKanimSummaryPreviewPlaceholder();
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            bitmap.DecodePixelWidth = 420;
            bitmap.EndInit();
            bitmap.Freeze();

            kanimSummaryPreviewImage.Source = bitmap;
            kanimSummaryPreviewImage.Visibility = Visibility.Visible;
            kanimSummaryPreviewPlaceholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            SetKanimSummaryPreviewPlaceholder();
        }
    }

    private void SetKanimSummaryPreviewPlaceholder()
    {
        kanimSummaryPreviewImage.Source = null;
        kanimSummaryPreviewImage.Visibility = Visibility.Collapsed;
        kanimSummaryPreviewPlaceholder.Visibility = Visibility.Visible;
    }

    private void UpdateScmlSummaryPreview()
    {
        string path = conversionViewModel.ScmlPath?.Trim() ?? string.Empty;
        string? previewPath = TryFindScmlPreviewImage(path);
        if (previewPath is null)
        {
            SetScmlSummaryPreviewPlaceholder();
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(Path.GetFullPath(previewPath), UriKind.Absolute);
            bitmap.DecodePixelWidth = 420;
            bitmap.EndInit();
            bitmap.Freeze();

            scmlSummaryPreviewImage.Source = bitmap;
            scmlSummaryPreviewImage.Visibility = Visibility.Visible;
            scmlSummaryPreviewPlaceholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            SetScmlSummaryPreviewPlaceholder();
        }
    }

    private string? TryFindScmlPreviewImage(string scmlPath)
    {
        if (string.IsNullOrWhiteSpace(scmlPath) ||
            !fileSystem.FileExists(scmlPath) ||
            !scmlPath.EndsWith(".scml", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(scmlPath)) ?? string.Empty;
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true
            };
            using XmlReader reader = XmlReader.Create(scmlPath, settings);
            XDocument document = XDocument.Load(reader);
            var referencedImages = document
                .Descendants("file")
                .Select(file => new
                {
                    Path = Path.GetFullPath(Path.Combine(directory, (string?)file.Attribute("name") ?? string.Empty)),
                    Width = (int?)file.Attribute("width") ?? 0,
                    Height = (int?)file.Attribute("height") ?? 0
                })
                .Where(item => item.Width > 0 && item.Height > 0 && fileSystem.FileExists(item.Path))
                .OrderByDescending(item => (long)item.Width * item.Height)
                .Select(item => item.Path)
                .FirstOrDefault();
            if (!string.IsNullOrEmpty(referencedImages))
            {
                return referencedImages;
            }

            return Directory
                .EnumerateFiles(directory, "*.png", SearchOption.TopDirectoryOnly)
                .OrderByDescending(file => new FileInfo(file).Length)
                .FirstOrDefault();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void SetScmlSummaryPreviewPlaceholder()
    {
        scmlSummaryPreviewImage.Source = null;
        scmlSummaryPreviewImage.Visibility = Visibility.Collapsed;
        scmlSummaryPreviewPlaceholder.Visibility = Visibility.Visible;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Find<FrameworkElement>("ConversionWorkspace").Visibility != Visibility.Visible)
        {
            return;
        }

        e.Effects = TryGetDroppedFiles(e, out string[] files) &&
            (mainTabs.SelectedItem == scmlTab ? IsScml(files) : IsKanim(files))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (Find<FrameworkElement>("ConversionWorkspace").Visibility != Visibility.Visible)
        {
            return;
        }

        if (!TryGetDroppedFiles(e, out string[] files))
        {
            return;
        }

        if (mainTabs.SelectedItem == scmlTab)
        {
            string? scml = files.FirstOrDefault(f => f.EndsWith(".scml", StringComparison.OrdinalIgnoreCase));
            if (scml != null)
            {
                scmlPath.Text = scml;
                conversionViewModel.AppendScmlMessage($"拖放SCML文件: {Path.GetFileName(scml)}");
            }
            else
            {
                conversionViewModel.AppendScmlMessage("拖放的不是有效的SCML文件", true);
            }
            return;
        }

        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            string extension = Path.GetExtension(file).ToLowerInvariant();
            bool isTxt = extension == ".txt";
            if (extension == ".png")
            {
                pngPath.Text = file;
                conversionViewModel.AppendKanimMessage($"已拖入: {name}");
            }
            else if (isTxt && !Properties.Default.EnableTxtToBytes)
            {
                conversionViewModel.AppendKanimMessage($"拖入txt文件被禁止，请在设置中启用.txt支持: {name}", true);
            }
            else if (file.EndsWith("_anim.bytes", StringComparison.OrdinalIgnoreCase) || file.EndsWith("_anim.txt", StringComparison.OrdinalIgnoreCase))
            {
                animPath.Text = file;
                conversionViewModel.AppendKanimMessage(isTxt ? $"已拖入 .txt 文件，等待转换: {name}" : $"已拖入: {name}");
            }
            else if (file.EndsWith("_build.bytes", StringComparison.OrdinalIgnoreCase) || file.EndsWith("_build.txt", StringComparison.OrdinalIgnoreCase))
            {
                buildPath.Text = file;
                conversionViewModel.AppendKanimMessage(isTxt ? $"已拖入 .txt 文件，等待转换: {name}" : $"已拖入: {name}");
            }
            else
            {
                conversionViewModel.AppendKanimMessage(isTxt ? $"不支持的txt文件格式: {name}" : $"不支持的文件类型: {name}", true);
            }
        }
    }

    private void TryOpenFolder(string folderPath)
    {
        if (!Properties.Default.OpenFolderAfterConvert || string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        try
        {
            string fullPath = Path.GetFullPath(folderPath);
            fileSystem.EnsureDirectory(fullPath);
            externalLauncher.Open(fullPath);
        }
        catch
        {
            try
            {
                externalLauncher.Open(Path.GetFullPath(folderPath));
            }
            catch (Exception ex)
            {
                ShowMessage($"打开文件夹失败：{ex.Message}", "错误", PackIconKind.AlertCircle);
            }
        }
    }

    private bool EnsureOniResourceBridgeModInstalled()
    {
        if (OniResourceBridgeModInstaller.IsInstalled())
        {
            return true;
        }

        if (!OniResourceBridgeModInstaller.CanInstallBundledMod(out string zipPath))
        {
            ShowMessage($"没有在缺氧 Mods 目录中找到 ONI Resource Bridge 模组，也没有找到内置模组包：\n{zipPath}", "缺少 ONI Resource Bridge", PackIconKind.AlertCircle);
            return false;
        }

        MessageBoxResult result = CustomMessageBox.Show(
            owner,
            "没有在缺氧 Mods 目录中找到 ONI Resource Bridge 模组。\n\n" +
            $"是否将内置模组解压到：\n{OniResourceBridgeModInstaller.TargetModDirectory}\n\n" +
            "安装后需要重启缺氧，并在模组列表中启用它。",
            "安装 ONI Resource Bridge 模组",
            PackIconKind.HelpCircleOutline,
            MessageBoxButton.YesNo);
        if (result != MessageBoxResult.Yes)
        {
            return false;
        }

        try
        {
            OniResourceBridgeModInstaller.InstallBundledMod();
            ShowMessage($"ONI Resource Bridge 模组已安装到：\n{OniResourceBridgeModInstaller.TargetModDirectory}\n\n请重启缺氧，并在模组列表中启用它。", "安装完成", PackIconKind.CheckCircle);
            return true;
        }
        catch (Exception ex)
        {
            ShowMessage($"安装 ONI Resource Bridge 模组失败：\n{ex.Message}", "安装失败", PackIconKind.AlertCircle);
            return false;
        }
    }

    private void ShowBatchResult(
        ConversionBatchResult result,
        string title,
        string outputDirectory,
        IEnumerable<string> logLines)
    {
        int successCount = result.Results.Count(item => item.Succeeded);
        int failureCount = result.Results.Count - successCount;
        string? reportPath = failureCount > 0
            ? TryWriteBatchFailureReport(result, outputDirectory, logLines)
            : null;

        if (!result.WasCanceled && failureCount == 0 && Properties.Default.NoSuccessPopup)
        {
            return;
        }

        string message = result.WasCanceled
            ? $"批量转换已取消：成功 {successCount} / {result.Results.Count}"
            : $"批量转换完成：成功 {successCount} / {result.Results.Count}";
        if (reportPath is not null)
        {
            message += $"\n\n失败报告：{reportPath}";
        }

        ShowMessage(
            message,
            title,
            PackIconKind.Information);
    }

    private string? TryWriteBatchFailureReport(
        ConversionBatchResult result,
        string outputDirectory,
        IEnumerable<string> logLines)
    {
        try
        {
            fileSystem.EnsureDirectory(outputDirectory);
            string reportPath = Path.Combine(
                outputDirectory,
                $"KAnimGui_BatchFailures_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            var lines = new List<string>
            {
                "KAnimGui 批量转换失败报告",
                $"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                string.Empty
            };
            lines.AddRange(result.Results
                .Where(item => !item.Succeeded)
                .Select((item, index) =>
                    $"失败项 {index + 1}：{item.OutputDirectory ?? "未知输出目录"}\n错误：{item.ErrorMessage ?? "未知错误"}"));
            lines.AddRange(logLines
                .Where(line => line.Contains("[错误]", StringComparison.OrdinalIgnoreCase))
                .Select(line => $"日志：{line}"));
            File.WriteAllLines(reportPath, lines);
            return reportPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private bool ConfirmOverwrite(IReadOnlyList<string> outputDirectories)
    {
        string preview = string.Join(
            Environment.NewLine,
            outputDirectories.Take(5).Select(path => $"• {path}"));
        if (outputDirectories.Count > 5)
        {
            preview += $"{Environment.NewLine}• ... 以及另外 {outputDirectories.Count - 5} 个目录";
        }

        MessageBoxResult result = CustomMessageBox.Show(
            owner,
            $"以下输出目录已经存在，继续转换可能覆盖已有文件：\n\n{preview}\n\n是否继续？",
            "确认覆盖输出",
            PackIconKind.Alert,
            MessageBoxButton.YesNo);
        return result == MessageBoxResult.Yes;
    }

    private bool TryGetCurrentKanimFileSet(out string png, out string anim, out string build)
    {
        png = pngPath.Text?.Trim() ?? string.Empty;
        anim = animPath.Text?.Trim() ?? string.Empty;
        build = buildPath.Text?.Trim() ?? string.Empty;
        return fileSystem.FileExists(png) && fileSystem.FileExists(anim) && fileSystem.FileExists(build);
    }

    private bool EnsureOutputDirectoryReady(string path)
    {
        try
        {
            if (fileSystem.TryEnsureWritableDirectory(path, out string? error))
            {
                return true;
            }
            ShowMessage($"输出目录不可写：{error}", "输出目录错误", PackIconKind.FolderAlert);
        }
        catch (Exception ex)
        {
            ShowMessage($"输出目录不可写：{ex.Message}", "输出目录错误", PackIconKind.FolderAlert);
        }
        return false;
    }

    private void SetDefaultOutputDirectory()
    {
        if (string.IsNullOrWhiteSpace(conversionViewModel.KanimOutputDirectory))
        {
            conversionViewModel.KanimOutputDirectory = ConversionOutputPathResolver.KanimToScmlDirectory;
        }
        if (string.IsNullOrWhiteSpace(conversionViewModel.ScmlOutputDirectory))
        {
            conversionViewModel.ScmlOutputDirectory = ConversionOutputPathResolver.ScmlToKanimDirectory;
        }

        fileSystem.EnsureDirectory(conversionViewModel.KanimOutputDirectory);
        fileSystem.EnsureDirectory(conversionViewModel.ScmlOutputDirectory);
    }

    private void SelectSingleFile(string filter, TextBox target)
    {
        var dialog = new OpenFileDialog { Multiselect = false, Filter = filter };
        if (dialog.ShowDialog() == true)
        {
            target.Text = dialog.FileName;
        }
    }

    private void SelectFolderPath(TextBox target)
    {
        var dialog = new VistaFolderBrowserDialog
        {
            Description = "请选择一个文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog() == true)
        {
            target.Text = dialog.SelectedPath;
        }
    }

    private void ShowMessage(string message, string title, PackIconKind iconKind)
    {
        var messageBox = new CustomMessageBox(message, title, iconKind);
        TrySetOwner(messageBox);
        messageBox.ShowDialog();
    }

    private bool TrySetOwner(Window child)
    {
        if (!owner.IsLoaded || !owner.IsVisible)
        {
            return false;
        }
        try
        {
            child.Owner = owner;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool TryGetDroppedFiles(DragEventArgs e, out string[] files)
    {
        files = Array.Empty<string>();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }
        files = e.Data.GetData(DataFormats.FileDrop) as string[] ?? Array.Empty<string>();
        return files.Length > 0;
    }

    private static bool IsScml(IEnumerable<string> files) =>
        files.Any(file => file.EndsWith(".scml", StringComparison.OrdinalIgnoreCase));

    private static bool IsKanim(IEnumerable<string> files) =>
        files.Any(file => KanimFileMatcher.IsKanimFile(file, Properties.Default.EnableTxtToBytes));

    private static string GetKanimFileFilter(string title, string suffix) =>
        Properties.Default.EnableTxtToBytes
            ? $"{title}|*{suffix}.bytes;*{suffix}.txt|Bytes 文件|*{suffix}.bytes|Txt 文件|*{suffix}.txt"
            : $"{title}|*{suffix}.bytes";

    private T Find<T>(string name) where T : class => (root.FindName(name) as T)
        ?? throw new InvalidOperationException($"Main window control '{name}' was not found.");
}
