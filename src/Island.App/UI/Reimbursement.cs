using System;
using System.IO;
using Island.App.Persistence;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using MailKit;
using MailKit.Search;
using MimeKit;
using Windows.Storage;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography.DataProtection;
using System.Runtime.InteropServices.WindowsRuntime;

namespace Island.App.UI;

internal sealed partial class Reimbursement : Window
{
    static Reimbursement? view;
    internal static ProofCleanup CleanupPlan()
    {
        if (busy || view?.dirty == true) throw new IOException("请先完成正在进行的报销操作。");
        if (storageError != "") throw new IOException(storageError);
        return new ProofCleanup(D, ProofRoot);
    }
    internal static int DeleteProofs(ProofCleanup plan, HashSet<string> months)
    {
        if (busy || view?.dirty == true || !IslandStorage.Same(plan.Root, ProofRoot)) throw new IOException("报销状态已变化，请重新打开清理面板。");
        var retained = plan.Delete(months, Save);
        Update();
        if (view?.main == true) view.Draw();
        return retained;
    }
    internal static List<FileInfo> UnusedFiles()
    {
        if (busy) throw new IOException("报销处理中，请稍后重试。");
        if (!File.Exists(Config)) return [];
        var disk = JsonSerializer.Deserialize<ClaimData>(File.ReadAllText(Config)) ?? throw new IOException("无法核对凭证索引。");
        if (storageError != "") throw new IOException(storageError);
        var keep = D.Files.Concat(disk.Files).Select(f => ProofStorage.Location(ProofRoot, f.Month, f.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ProofStorage.Files(ProofRoot).Where(f => !keep.Contains(f.FullName)).ToList();
    }
    DateTime month = Current;
    string M => Key(month);
    static readonly TextBlock Home = new() { FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    static readonly Border Dot = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 8, 0) };
    static readonly TextBlock Arrow = new() { Text = "›", FontSize = 21, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 2) };
    internal static Button HomeEntry()
    {
        var button = ExpandedTabs.MakeFlatButton("");
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(0, 0, 0, 16);
        button.Height = 32;
        Home.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Accent);
        Arrow.SetResourceReference(TextBlock.ForegroundProperty, IslandTheme.Accent);
        Home.FontWeight = FontWeights.SemiBold;
        DockPanel.SetDock(Arrow, Dock.Right);
        button.Content = new DockPanel { Children = { Dot, Arrow, Home } };
        button.Click += (_, _) => OpenFromSummary();
        button.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("Tag") { Source = Home });
        button.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("Tag") { Source = Home });
        Update();
        return button;
    }
    static Brush Color(string hex) => hex switch
    {
        "#141519" or "#121318" => SettingsRows.Canvas,
        "#34353E" or "#444651" or "#33343D" or "#33343C" or "#55565D" => SettingsRows.Rule,
        "#16171F" or "#1C1D22" => SettingsRows.Field,
        "#42434A" or "#53545C" => SettingsRows.Grip,
        "#31333F" => SettingsRows.Hover,
        "#B5BEFF" or "#BEC4FF" or "#C1C8FF" or "#A9DFC7" or "#9EE2C7" => SettingsRows.Accent.Color.ToString() == "#FF79D3F4" ? SettingsRows.Brush("#B5BEFF") : SettingsRows.Accent,
        "#BEC0CA" or "#C5C6D1" or "#A7A8B6" or "#A9B0BD" or "#ABABAF" => SettingsRows.Muted,
        "#1D1E24" or "#1A1B20" or "#202127" or "#20222C" or "#1D1F24" => SettingsRows.Surface,
        "#E4E5EF" or "#FAFAFE" or "#EBEBF1" => SettingsRows.Ink,
        _ => SettingsRows.Brush(hex)
    };
    static Brush WarningInk => Color(SettingsRows.Canvas.Color.R > 150 ? "#B42330" : "#FF858B");


    static void Update()
    {
        var reminder = Reminder();
        var m = Key(reminder != "" ? DefaultMonth : Current);
        DisplaySummary(m, reminder);
        if (reminder == "") reminderWindow?.Close();
    }

    static void DisplaySummary(string m, string reminder)
    {
        int pending = Items(m).Count(f => !f.Approved);
        bool late = reminder != "";
        bool submitted = D.Sent.ContainsKey(m);
        bool hasProofs = Items(m).Any();
        int missing = !submitted && hasProofs ? Missing(m) : 0;
        string status = pending > 0 ? $"{pending} 笔待确认"
            : submitted ? (Reimbursed(m) ? "已报销" : "已提交")
            : missing > 0 ? $"缺 {missing} 项凭证"
            : hasProofs ? "已确认" : "";
        if (late) status = pending > 0 ? reminder.Split('·')[0].Trim() + " · " + status : reminder;

        bool warning = late || pending > 0 || missing > 0;
        Home.FontSize = late ? 15 : 16;
        Home.Tag = status == "" ? "AI 报销" : "AI 报销 · " + status;
        Home.Inlines.Clear();
        Home.Inlines.Add("AI 报销");
        Dot.Visibility = status == "" ? Visibility.Collapsed : Visibility.Visible;
        if (status == "") return;
        var ink = warning ? WarningInk : Color(SettingsRows.Canvas.Color.R > 150 ? "#087549" : "#73E0AC");
        Dot.Background = ink;
        Home.Inlines.Add(new System.Windows.Documents.Run(" · " + status) { Foreground = ink });
    }
    internal static void Compact(StackPanel panel)
    {
        if (Reminder() is not { Length: > 0 } s) return;
        var text = new TextBlock { Text = $"{DefaultMonth.Month}月报销  " + s + "  ", Foreground = WarningInk, VerticalAlignment = VerticalAlignment.Center };
        text.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; Open(true); };
        panel.Children.Add(text);
    }
    internal static void OpenFromSummary() => Open(Reminder() != "");
    static void Open(bool late = false)
    {
        if (view == null) { view = new(); view.Show(); }
        if (!view.dirty) view.Switch(late ? DefaultMonth : Current, late);
        view.WindowState = WindowState.Normal; view.Activate();
    }
    static bool KeyboardFocusedInput() => System.Windows.Input.Keyboard.FocusedElement is TextBox or PasswordBox; static DateTime next;
    internal static async void Tick()
    {
        var t = DateTime.Now;
        if (t < next || busy) return;
        next = t.AddSeconds(30);
        Update();
        var slot = t.Hour * 60 + t.Minute;
        var offset = t.Day == 3 ? 2 : 0; var id = t.ToString("yyyyMMdd") + (slot >= D.Reminders[offset + 1] ? "pm" : "am");
        bool alert = Reminder() != "" && slot >= D.Reminders[offset] && D.Alert != id;
        var due = t.Date.Add(D.Time);
        if (due > t) due = due.AddDays(-1);
        if (D.Mode == 2 && (D.Day & 127) > 0) while ((D.Day & (1 << (int)due.DayOfWeek)) == 0) due = due.AddDays(-1);
        if (view?.dirty != true && !KeyboardFocusedInput() && ScanReady && t >= retryAfter && t.Day != 3 && (alert || (D.Mode == 0 ? t >= D.Last.AddHours(D.Hours) : D.Last < due)))
            await Run(() => Scan(DefaultMonth));
        if (alert && Reminder() != "")
        {
            D.Alert = id;
            try { Save(); } catch (IOException) { }
            if (!WorkMode.Active) AlertCard(t);
        }
    }
    static async Task Run(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        try { await work(); Save(); }
        catch (Exception ex) { D.Status = ex.Message; }
        finally { busy = false; Update(); if (view?.main == true) view.Draw(); else if (view != null && D.Status != "") Notice(D.Status); }
    }
    static async Task<(string Text, decimal Amount)> Recognize(string path, bool pdf)
    {
        string text = "";
        if (pdf)
        {
            try { text = await Task.Run(() => { using var doc = UglyToad.PdfPig.PdfDocument.Open(path); return doc.GetPage(1).Text; }); }
            catch (Exception) {/* Scanned documents use Windows rendering below. */}
            if (ReadMoney(text) > 0 && Regex.Replace(text, @"\s", "").Contains(Company)) return (text, ReadMoney(text));
        }
        var engine = Chinese() ?? OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null) return (text, ReadMoney(text));
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        if (pdf)
        {
            var doc = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
            using var page = doc.GetPage(0);
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = 2400 });
        }
        else
        {
            var bytes = await File.ReadAllBytesAsync(path);
            if (Format(bytes) == ".png") bytes = ClipboardImage(Decode(bytes));
            await stream.WriteAsync(bytes.AsBuffer());
        }
        stream.Seek(0);
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
        double factor = Math.Min(1d, (double)OcrEngine.MaxImageDimension / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform { ScaledWidth = Math.Max(1u, (uint)(decoder.PixelWidth * factor)), ScaledHeight = Math.Max(1u, (uint)(decoder.PixelHeight * factor)) };
        async Task<(string Text, decimal Amount, bool Payment, bool Review)> Read(BitmapTransform size)
        {
            using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, size, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            var result = await engine.RecognizeAsync(bmp);
            bool review = false;
            var payment = pdf ? null : PaymentScreenshot.Read(result.Lines.Where(l => l.Words.Count > 0).Select(line =>
            {
                var box = line.Words.MaxBy(w => w.BoundingRect.Height)!.BoundingRect;
                return new PaymentScreenshot.Line(line.Text, line.Words.Min(w => w.BoundingRect.X), box.Y + box.Height / 2, box.Height);
            }), out review);
            var combined = text + "\n" + result.Text;
            return (combined, payment ?? ReadMoney(combined), payment.HasValue, review);
        }

        var best = await Read(transform);
        // Widen tightly spaced digits on retry. The Chinese recognizer can merge a 1 and the decimal point.
        foreach (double stretch in new[] { 1.35, 1.0 })
        {
            if (best.Amount > 0 || best.Review) break;
            if (stretch != 1 && !best.Payment) continue;
            uint width = (uint)Math.Min(900 * stretch, OcrEngine.MaxImageDimension);
            uint height = (uint)Math.Max(1, 900d * decoder.PixelHeight / decoder.PixelWidth);
            if (height > OcrEngine.MaxImageDimension || (width == transform.ScaledWidth && height == transform.ScaledHeight)) continue;
            var retry = await Read(new BitmapTransform { ScaledWidth = width, ScaledHeight = height });
            if (best.Payment && !retry.Payment) continue;
            if (retry.Amount > 0 || retry.Payment || string.IsNullOrWhiteSpace(best.Text)) best = retry;
        }
        return (best.Text, best.Amount);
    }

    static byte[] ClipboardImage(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }
    static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var frame = System.Windows.Media.Imaging.BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if ((long)frame.PixelWidth * frame.PixelHeight > 64000000) throw new InvalidDataException("图片尺寸过大，请缩小后上传。");
        if (frame.Format == PixelFormats.Bgra32)
        {
            int stride = frame.PixelWidth * 4;
            var pixels = new byte[stride * frame.PixelHeight];
            frame.CopyPixels(pixels, stride, 0);
            // Some clipboard encoders write RGB values with an entirely empty alpha channel.
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] != 0) return frame;
            return BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        }
        return frame;
    }
    static async Task<byte[]> Attachment(string path, bool payment)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        var pdf = Format(bytes) == ".pdf";
        if (!payment)
        {
            if (pdf) return bytes;
            var image = Decode(bytes);
            var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            var scale = 842d / Math.Max(image.PixelWidth, image.PixelHeight);
            double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
            var page = builder.AddPage(w, h);
            page.AddJpeg(Jpg(image, false), new UglyToad.PdfPig.Core.PdfRectangle(0, 0, w, h));
            return builder.Build();
        }
        if (!pdf) return Jpg(Decode(bytes));
        var document = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
        if (document.PageCount == 0) throw new InvalidDataException("PDF 没有可打印页面。");
        double ratio = 0;
        for (uint i = 0; i < document.PageCount; i++)
        {
            using var page = document.GetPage(i);
            ratio += page.Size.Height / page.Size.Width;
        }
        int width = (int)Math.Min(2000, 6500 / ratio);
        if (width < 600) throw new InvalidDataException("付款凭证页数过多，合并后无法清晰打印，请上传对应的交易页。");
        var visual = new DrawingVisual();
        double top = 0;
        using (var dc = visual.RenderOpen())
        {
            for (uint i = 0; i < document.PageCount; i++)
            {
                using var page = document.GetPage(i);
                using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)width });
                stream.Seek(0);
                using var reader = stream.AsStreamForRead();
                var bitmap = System.Windows.Media.Imaging.BitmapFrame.Create(reader, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                dc.DrawImage(bitmap, new Rect(0, top, width, bitmap.PixelHeight)); top += bitmap.PixelHeight;
            }
        }
        var target = new RenderTargetBitmap(width, (int)top, 96, 96, PixelFormats.Pbgra32); target.Render(visual);
        return Jpg(target);
    }
    static byte[] Jpg(BitmapSource src, bool pad = true)
    {
        double w = pad ? Math.Max(src.PixelWidth, src.PixelHeight / 1.5) : src.PixelWidth, h = pad ? Math.Max(src.PixelHeight, src.PixelWidth / 1.5) : src.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            dc.DrawImage(src, new Rect((w - src.PixelWidth) / 2, (h - src.PixelHeight) / 2, src.PixelWidth, src.PixelHeight));
        }
        var target = new RenderTargetBitmap((int)Math.Ceiling(w), (int)Math.Ceiling(h), 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
        using var ms = new MemoryStream(); encoder.Save(ms); return ms.ToArray();
    }
    static async Task<string> Protect(string value) => Convert.ToBase64String((await new DataProtectionProvider("LOCAL=user").ProtectAsync(System.Text.Encoding.UTF8.GetBytes(value).AsBuffer())).ToArray());
    static async Task<string> Reveal(string value) => System.Text.Encoding.UTF8.GetString((await new DataProtectionProvider().UnprotectAsync(Convert.FromBase64String(value).AsBuffer())).ToArray());
    static void Launch(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    readonly StackPanel body = new() { Margin = new Thickness(18) };
    bool main, dirty;

    static OcrEngine? Chinese()
    {
        try
        {
            var lang = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(l => l.LanguageTag.StartsWith("zh-Hans") || l.LanguageTag == "zh-CN");
            return lang == null ? null : OcrEngine.TryCreateFromLanguage(lang);
        }
        catch { return null; }
    }
    static bool installing;
    static async void Check()
    {
        if (installing) return;
        string checks = "文字 PDF  ·  已内置\n手动填写金额  ·  可用\n邮箱收取  ·  " + (D.Host != "" && D.Email != "" && D.Secret != "" ? "已配置" : "未配置") + "\n报销发送  ·  " + (D.Smtp != "" && D.From != "" && D.Password != "" ? "已配置" : "未配置") + "\n本月待补凭证  ·  " + Missing(Key(Current)) + " 项\n";
        if (Chinese() != null) { Notice(checks + "简体中文 OCR  ·  可用\n\n邮箱仅检查配置，未联网发送。", "报销环境检测"); return; }
        if (!Ask(checks + "缺少简体中文 OCR，截图和扫描件可能需要手填。\n现在通过 Windows 安装中文基础组件和 OCR？需要管理员权限，可能下载系统组件。")) return;
        installing = true;
        try
        {
            foreach (var component in new[] { "Basic", "OCR" })
            {
                using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "Dism.exe"), $"/Online /Add-Capability /CapabilityName:Language.{component}~~~zh-CN~0.0.1.0 /NoRestart /Quiet") { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
                await p.WaitForExitAsync();
                if (p.ExitCode == 3010) { Notice("请重启 Windows 后重新检测。"); return; }
                if (p.ExitCode != 0) throw new Exception($"Windows 安装失败 0x{p.ExitCode:X8}，请检查 Windows 更新或公司更新策略。");
            }
            Notice(Chinese() != null ? "中文 OCR 已安装并通过检测。" : "请重启灵动岛后重新检测中文 OCR。");
        }
        catch (Exception e) { Notice(e.Message, "中文 OCR 安装"); }
        finally { installing = false; }
    }
    static Border Box(UIElement child, string fill = "#1D1E24", int pad = 12, int radius = 9) => new() { Child = child, Background = Color(fill), BorderBrush = Color("#34353E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(radius), Padding = new Thickness(pad), Margin = new Thickness(0, 5, 0, 5) };
    static StackPanel Line(params UIElement[] children)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var x in children) p.Children.Add(x); return p;
    }
    static DockPanel Pair(UIElement first, UIElement last)
    {
        var p = new DockPanel(); DockPanel.SetDock(last, Dock.Right); p.Children.Add(last); p.Children.Add(first); return p;
    }
    static TextBlock Head(string s, int size = 16)
    {
        var t = T(s, size, "#FAFAFE"); t.FontWeight = FontWeights.SemiBold; return t;
    }
    static Button Flat(string label, Action action)
    {
        var b = B(label, action); b.Background = Brushes.Transparent; b.Foreground = Color("#BEC4FF"); return b;
    }
    static Button Glyph(string symbol, string hint, Action action, bool active = false)
    {
        var b = B(symbol, action, active); b.ToolTip = hint; b.FontFamily = new FontFamily("Segoe MDL2 Assets"); b.FontSize = 21; b.Padding = new Thickness(22, 10, 22, 10); if (!active) b.Background = Brushes.Transparent; return b;
    }
    static void Frame(Window w, UIElement content)
    {
        w.WindowStyle = WindowStyle.None; w.AllowsTransparency = true; w.Background = Brushes.Transparent; w.ResizeMode = ResizeMode.NoResize;
        var root = Box(content, "#121318", 0, 20); root.Margin = new Thickness(9);
        root.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = .34 };
        w.Content = root;
    }
    static Window Card(string title, StackPanel content, bool modal)
    {
        var owner = modal ? Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.IsActive && x.IsVisible) : null;
        var w = new Window { Title = title, Width = 526, SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height - 20, ShowInTaskbar = false, Topmost = owner == null, WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner };
        if (owner != null) w.Owner = owner;
        var grip = new Border { Height = 4, Width = 40, Background = SettingsRows.Grip, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 10, 0, 8) };
        var panel = new StackPanel { Margin = new Thickness(20, 0, 20, 18) };
        panel.Children.Add(grip); panel.Children.Add(content);
        Frame(w, new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        w.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) w.Close(); };
        grip.MouseLeftButtonDown += (_, _) => w.DragMove();
        return w;
    }
    static Button CloseControl(Window w)
    {
        var b = B("×", w.Close, false, true); b.Background = Brushes.Transparent; b.Padding = new Thickness(8); b.FontSize = 18; return b;
    }
    static bool Prompt(string message, string title, string? confirm = null)
    {
        var content = new StackPanel(); var w = Card(title, content, true);
        content.Children.Add(Pair(Head(title, 18), CloseControl(w)));
        var copy = T(message, 14); copy.LineHeight = 24;
        content.Children.Add(Box(copy, "#1D1E24", 8));
        var buttons = Line(); buttons.HorizontalAlignment = HorizontalAlignment.Right;
        if (confirm != null) buttons.Children.Add(B("取消", w.Close, false, true));
        var ok = B(confirm ?? "知道了", () => w.DialogResult = true, true, true);
        ok.MinWidth = 112; ok.Height = 36; buttons.Children.Add(ok); content.Children.Add(buttons);
        return w.ShowDialog() == true;
    }
    static void Notice(string message, string title = "AI 报销") => Prompt(message, title);
    internal static void DismissReminder() => reminderWindow?.Close();
    static Window? reminderWindow;
    static void AlertCard(DateTime t)
    {
        reminderWindow?.Close();
        var p = new StackPanel();
        var w = Card("AI 报销提醒", p, false); reminderWindow = w;
        w.Closed += (_, _) => reminderWindow = null;
        var last = t.Day == 3;
        var badge = Box(T($"◷   {t:M月d日}    {t:HH:mm}    " + (last ? "今天截止" : "明天截止"), 15, last ? "#FF9999" : "#FFD17A"), last ? "#3C2529" : "#3C3021", 2, 18);
        badge.HorizontalAlignment = HorizontalAlignment.Left; badge.BorderThickness = new Thickness(0);
        p.Children.Add(Pair(badge, CloseControl(w)));
        var m = Key(t.AddMonths(-1));
        var pending = D.Agents.Where(a => a.Skip != m && !Items(m).Any(f => f.Agent == a.Agent && f.Kind != "其他" && f.Approved)).ToArray();
        var absent = pending.Where(a => !Items(m).Any(f => f.Agent == a.Agent)).ToArray();
        var first = absent.FirstOrDefault();
        var names = string.Join("、", absent.Select(a => a.Agent));
        var msg = first == null ? (Items(m).Any(f => !f.Approved) ? "请核对凭证金额后提交报销。" : "凭证已齐，请在截止前提交报销。") :
            last ? $"请手动上传 {names} 的 " + (absent.All(a => !a.PaymentProof) ? "发票。" : "报销凭证。") :
            $"还缺 {names} 的凭证，暂时无法一键报销。";
        var desc = Head(msg, 16); desc.Margin = new Thickness(5, 10, 5, 16); p.Children.Add(desc);
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        void Add(string title, Action action, bool primary)
        {
            var button = B(title, action, primary); button.Height = 41; button.FontSize = 15; actions.Children.Add(button);
        }
        if (first != null) Add(first.PaymentProof ? "上传付款凭证" : "上传发票", () =>
        {
            w.Close(); Open(true);
            if (view == null || view.dirty) return;
            view.month = new DateTime(t.Year, t.Month, 1).AddMonths(-1); view.details = first.Agent; view.Draw(); view.PickFile(first);
        }, true);
        else Add("打开报销面板", () => { w.Close(); Open(true); }, true);
        if (!last && absent.Any(a => !a.PaymentProof) && D.Email != "") Add("立即扫描", () => { w.Close(); Open(true); _ = Run(() => Scan(t.AddMonths(-1))); }, false);
        p.Children.Add(actions); w.Show();
    }
    void PickFile(Claim a)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "PDF 或图片|*.pdf;*.jpg;*.jpeg;*.png;*.bmp" };
        if (picker.ShowDialog(this) == true) Read(a, picker.FileName);
    }
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, PanningMode = PanningMode.VerticalOnly };
    string? details;

    static DateTime Current => new(DateTime.Today.Year, DateTime.Today.Month, 1);
    bool catchup;
    bool Past => month < Current && !(catchup && DateTime.Today.Day <= 3 && month == Current.AddMonths(-1));
    bool Future => month > Current;
    void Switch(DateTime value, bool late = false)
    {
        if (dirty && !Ask("尚有未应用的金额修改，放弃并切换月份？")) return;
        month = new DateTime(value.Year, value.Month, 1); catchup = late; details = null; Draw();
    }
    static Button Selector(string value, Action click)
    {
        var b = B(value + "    ▾", click); b.Background = SettingsRows.Field; b.BorderThickness = new Thickness(1);
        b.BorderBrush = SettingsRows.Rule; b.MinHeight = 34; b.FontSize = 14; return b;
    }
    static void Choose(string title, string[] choices, int selected, Action<int> change, int columns = 4)
    {
        var content = new StackPanel(); var w = Card(title, content, true);
        content.Children.Add(Pair(Head(title), CloseControl(w)));
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = columns };
        Button? focus = null;
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i; var item = B(choices[i], () => { w.Close(); change(index); }, selected == i);
            item.MinHeight = 36; grid.Children.Add(item); if (i == selected) focus = item;
        }
        content.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        w.Loaded += (_, _) => focus?.BringIntoView(); w.ShowDialog();
    }
    void MonthPicker()
    {
        var p = new StackPanel(); var w = Card("选择报销月份", p, true);
        int year = month.Year;
        void Render()
        {
            p.Children.Clear();
            p.Children.Add(Pair(Line(Flat("❮", () => { if (year > 2000) year--; Render(); }), Head($"{year} 年"), Flat("❯", () => { if (year < Current.AddMonths(1).Year) year++; Render(); })), CloseControl(w)));
            var g = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
            for (int i = 1; i <= 12; i++)
            {
                var d = new DateTime(year, i, 1); var b = B($"{i} 月", () => { w.Close(); Switch(d); }, d == month);
                b.Height = 42; b.IsEnabled = d <= Current.AddMonths(1); g.Children.Add(b);
            }
            p.Children.Add(g); p.Children.Add(Flat("回到本月", () => { w.Close(); Switch(Current); }));
        }
        Render(); w.ShowDialog();
    }
    static Button Clock(int minutes, Action<int> save)
    {
        Button? selector = null;
        selector = Selector($"{minutes / 60:00}:{minutes % 60:00}", () =>
        {
            int hour = minutes / 60, minute = minutes % 60;
            var p = new StackPanel(); var w = Card("选择时间", p, true);
            p.Children.Add(Pair(Head("选择时间"), CloseControl(w)));
            var wheels = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            void Wheel(int count, int value, Action<int> set)
            {
                var stack = new StackPanel();
                for (int i = 0; i < count; i++)
                {
                    int n = i; var button = B($"{i:00} {(count == 24 ? "时" : "分")}", () => { }, false); button.Height = 35;

                    button.Click += (_, _) => { set(n); foreach (Button item in stack.Children) { item.Background = SettingsRows.Field; item.Foreground = SettingsRows.Ink; } button.Background = SettingsRows.Selection; button.Foreground = SettingsRows.Accent; };
                    button.Background = i == value ? SettingsRows.Selection : SettingsRows.Field; button.Foreground = i == value ? SettingsRows.Accent : SettingsRows.Ink;
                    stack.Children.Add(button);
                }
                var scroll = new ScrollViewer { Content = stack, Height = 205, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
                scroll.Loaded += (_, _) => scroll.ScrollToVerticalOffset(Math.Max(0, (value - 2) * 41));
                wheels.Children.Add(scroll);
            }
            Wheel(24, hour, h => hour = h); Wheel(60, minute, m => minute = m); p.Children.Add(wheels);
            p.Children.Add(B("确定", () => { minutes = hour * 60 + minute; save(minutes); selector!.Content = $"{hour:00}:{minute:00}    ▾"; w.Close(); }, true));
            w.ShowDialog();
        }); selector.MinWidth = 108; return selector;
    }
    void History(List<Proof> files)
    {
        var sent = D.Sent.TryGetValue(M, out var date);
        body.Children.Add(Pair(Head("历史预览", 16), Flat("回到本月", () => Switch(Current))));
        if (files.Count == 0 && !sent)
        {
            var empty = new StackPanel { Margin = new Thickness(12, 48, 12, 48), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(Head($"{month:yyyy 年 M 月} 暂无报销记录", 18));
            empty.Children.Add(T("这个月没有保存的凭证或提交记录。", 13, "#BEC0CA")); body.Children.Add(Box(empty)); return;
        }
        body.Children.Add(Box(Pair(Head($"¥{files.Sum(x => x.Effective):N2}", 24), T(sent ? $"{date:g} 已提交" : "未提交"))));
        foreach (var file in files) Row(ActivityPanel.SourceIcon(file.Agent), Head(file.Agent), T(file.Kind == "其他" ? "其他 · 不计金额" : $"{file.Kind} ¥{file.Amount:F2}"), B("查看凭证", () => Launch(file.File)));
        if (D.Replies.TryGetValue(M, out var reply)) body.Children.Add(Box(T(reply)));
    }

    void Header()
    {
        if (details == null) scroll.ScrollToTop();

        body.Children.Add(new Border { Height = 1, Background = Color("#33343C"), Margin = new Thickness(0, 6, 0, 10) });
        var nextMonth = Flat("❯", () => Switch(month.AddMonths(1))); nextMonth.IsEnabled = !Future;
        body.Children.Add(Pair(Head("AI 报销", 23), Line(Flat("❮", () => Switch(month.AddMonths(-1))), Selector(month.ToString("yyyy年M月"), MonthPicker), nextMonth)));
    }
    readonly StackPanel footer = new() { Margin = new Thickness(21, 0, 21, 14) };

    void ChoosePlatform(string? path, bool paste = false)
    {
        if (busy || Past) return;
        var agents = D.Agents.Where(a => a.Skip != M).ToArray();
        if (agents.Length == 0)
        {
            Notice(D.Agents.Count == 0 ? "请先在报销设置中添加平台。" : "本月所有平台均已标记为无费用，请先恢复要上传的平台。");
            return;
        }
        var panel = new StackPanel();
        var dialog = Card("选择报销平台", panel, true);
        panel.Children.Add(Pair(Head("选择报销平台", 19), CloseControl(dialog)));
        if (path == null)
        {
            var modes = SettingsRows.Choices(paste ? 1 : 0, i => paste = i == 1, "选择 PDF 或图片", "粘贴截图");
            modes.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Island;component/UI/SettingsChrome.xaml", UriKind.Relative) });
            SettingsRows.RegisterTheme(modes.Resources);
            modes.Margin = new Thickness(4, 10, 4, 6);
            panel.Children.Add(modes);
        }
        var hint = T(path == null ? $"{month:yyyy年M月}  ·  选择凭证所属的平台" : $"待导入  ·  {Path.GetFileName(path)}", 13, "#BEC0CA");
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hint.TextWrapping = TextWrapping.NoWrap;
        panel.Children.Add(hint);
        var tiles = new System.Windows.Controls.Primitives.UniformGrid { Columns = agents.Length == 1 ? 1 : 2 };
        panel.Children.Add(tiles);
        foreach (var a in agents)
        {
            var tile = B("", () =>
            {
                if (path != null) { dialog.Close(); Read(a, path); return; }
                if (!paste) { dialog.Close(); PickFile(a); return; }
                var image = Clipboard.GetImage();
                if (image == null) { hint.Text = "剪贴板中没有图片，请复制截图或切换到选择文件。"; hint.Foreground = WarningInk; return; }
                dialog.Close();
                _ = Run(() => Import(a, M, ClipboardImage(image)));
            });
            var kind = a.PaymentProof ? "付款凭证" : "发票";
            var title = Head(a.Agent, 14);
            title.Margin = new Thickness(0, 0, 0, 3);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var subtitle = T(kind, 12, "#BEC0CA");
            subtitle.FontWeight = FontWeights.Normal;
            subtitle.Margin = new Thickness(0);
            var labels = new StackPanel { Width = agents.Length == 1 ? 330 : 116, Children = { title, subtitle } };
            var arrow = SettingsRows.Icon("\uE76C", SettingsRows.Muted);
            arrow.Width = 12;
            tile.Content = Line(QuotaBrand.Icon(a.Agent, 34), labels, arrow);
            tile.Background = SettingsRows.Surface;
            tile.BorderBrush = SettingsRows.Rule;
            tile.BorderThickness = new Thickness(1);
            tile.Margin = new Thickness(4);
            tile.Height = 70;
            tile.ToolTip = $"{a.Agent} · {kind}";
            System.Windows.Automation.AutomationProperties.SetName(tile, $"{a.Agent}，{kind}");
            tile.MouseEnter += (_, _) => { tile.Background = SettingsRows.Selection; tile.BorderBrush = SettingsRows.Accent; };
            tile.MouseLeave += (_, _) => { tile.Background = SettingsRows.Surface; tile.BorderBrush = SettingsRows.Rule; };
            tiles.Children.Add(tile);
        }
        dialog.ShowDialog();
    }

    void ImportZone()
    {
        var upload = new StackPanel();
        var symbol = T("\uE753", 24); symbol.FontFamily = new FontFamily("Segoe MDL2 Assets"); symbol.HorizontalAlignment = HorizontalAlignment.Center;
        upload.Children.Add(symbol); upload.Children.Add(T("点击或拖入 PDF、图片  ·  Ctrl + V 粘贴截图", 16)); upload.HorizontalAlignment = HorizontalAlignment.Center;
        upload.VerticalAlignment = VerticalAlignment.Center;
        var zone = new Grid { Margin = new Thickness(0, 8, 0, 10), Height = 76, Background = Color("#1C1D22") };
        zone.Children.Add(new System.Windows.Shapes.Rectangle { Stroke = Color("#ABABAF"), StrokeDashArray = new DoubleCollection { 5, 4 }, RadiusX = 12, RadiusY = 12 }); zone.Children.Add(upload);

        zone.AllowDrop = true;
        zone.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) ChoosePlatform(paths[0]);
        };
        zone.MouseLeftButtonUp += (_, _) => ChoosePlatform(null);
        zone.Cursor = System.Windows.Input.Cursors.Hand;
        footer.Children.Add(zone);
    }

    Reimbursement()
    {
        Title = "灵动岛 · AI 报销"; Width = 660; Height = Math.Min(SystemParameters.WorkArea.Height, 818); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Microsoft YaHei UI"); UseLayoutRounding = true;
        var shell = new DockPanel(); var grip = new Border { Width = 45, Height = 5, Background = Color("#53545C"), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var bar = new Grid { Height = 44, Background = Brushes.Transparent };
        bar.Children.Add(grip); var controls = Line(Glyph("\uE921", "最小化", () => WindowState = WindowState.Minimized), Glyph("\uE922", "最大化 / 还原", () => WindowState = WindowState == WindowState.Normal ? WindowState.Maximized : WindowState.Normal), Glyph("\uE8BB", "关闭", Close)); foreach (Button c in controls.Children) { c.FontSize = 13; c.Padding = new Thickness(10, 6, 10, 6); }
        controls.HorizontalAlignment = HorizontalAlignment.Right; bar.Children.Add(controls);
        bar.MouseLeftButtonDown += (_, e) => { if (e.LeftButton == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
        DockPanel.SetDock(bar, Dock.Top); shell.Children.Add(bar);
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.V || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control ||
                e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase || Past || busy) return;
            e.Handled = true;
            ChoosePlatform(null, true);
        };
        body.Margin = new Thickness(21, 0, 21, 8); scroll.Content = body; shell.Children.Add(scroll); Frame(this, shell);
        Closed += (_, _) => view = null;
        Draw();
    }
    static TextBlock T(string s, int size = 13, string hex = "#E4E5EF") => new() { Text = s, FontSize = size, Foreground = Color(hex), Margin = new Thickness(6), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    static ControlTemplate FieldTemplate(Type type) => (ControlTemplate)System.Windows.Markup.XamlReader.Parse($$"""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{{type.Name}}">
<Border x:Name="outer" CornerRadius="7" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
<ScrollViewer x:Name="PART_ContentHost" VerticalScrollBarVisibility="Hidden" HorizontalScrollBarVisibility="Hidden"/>
</Border>
<ControlTemplate.Triggers><Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="outer" Property="BorderBrush" Value="#999FE9"/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>
""");
    static TextBox Input(string s, int w = 150) => new() { Template = FieldTemplate(typeof(TextBox)), Text = s, Width = w, Padding = new Thickness(8, 4, 8, 4), MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(4), Background = Color("#16171F"), Foreground = SettingsRows.Ink, CaretBrush = SettingsRows.Ink, BorderBrush = Color("#444651") };
    static Button B(string title, Action run, bool primary = false, bool allowBusy = false)
    {
        var b = new Button { Content = title, Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(3), Background = Color(primary ? "#B5BEFF" : "#31333F"), Foreground = primary ? SettingsRows.Canvas : SettingsRows.Ink, BorderThickness = new Thickness(0) };
        b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button"><Border x:Name="face" BorderThickness="{TemplateBinding BorderThickness}" BorderBrush="{TemplateBinding BorderBrush}" CornerRadius="8" Padding="{TemplateBinding Padding}" Background="{TemplateBinding Background}"><ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="face" Property="Opacity" Value=".76"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter TargetName="face" Property="Opacity" Value=".5"/></Trigger></ControlTemplate.Triggers></ControlTemplate>
""");
        b.Cursor = System.Windows.Input.Cursors.Hand; b.FontWeight = FontWeights.SemiBold;
        b.Click += (_, _) => { if (busy && !allowBusy) { Notice("正在处理，请稍候"); return; } try { run(); } catch (Exception e) { Notice(e.Message); } };
        return b;
    }
    void Row(params UIElement[] children)
    {
        var p = new WrapPanel();
        foreach (var x in children) p.Children.Add(x);
        body.Children.Add(new Border { Background = Color("#20222C"), CornerRadius = new CornerRadius(9), Padding = new Thickness(6), Margin = new Thickness(0, 3, 0, 3), Child = p });
    }
    void Refresh() { Save(); Update(); Draw(); }
    static bool Ask(string text) => Prompt(text, "确认报销操作", "确认");
    FrameworkElement ScanControl()
    {
        bool cutoff = DateTime.Today.Day == 3 && M == Key(DefaultMonth);
        var label = Future ? "下月暂不可扫描" : cutoff ? "今日请手动上传" : ScanReady ? "立即扫描邮箱" : "配置扫描邮箱";
        var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        var scan = B(label, () =>
        {
            if (!ScanReady) { NavigateSettings?.Invoke(Target.Mail); return; }
            if (DateTime.Today.Day == 3 && M == Key(DefaultMonth)) throw new Exception("截止当天请手动上传");
            caption.Text = "正在扫描…";
            _ = Run(() => Scan(month));
        });
        scan.IsEnabled = !Future && !cutoff;
        scan.Height = 42;
        scan.MinWidth = 150;
        scan.FontSize = 15;
        scan.Foreground = scan.BorderBrush = Color("#B5BEFF");
        scan.Background = SettingsRows.Field;
        scan.BorderThickness = new Thickness(1);
        scan.Content = Line(SettingsRows.Icon("\uE715", scan.Foreground), caption);
        System.Windows.Automation.AutomationProperties.SetName(scan, label);
        scan.ToolTip = !scan.IsEnabled ? label : ScanReady ? $"点击查找 {month:yyyy年M月} 的发票邮件并下载附件" : "前往设置，配置扫描发票的邮箱";
        scan.ContextMenu = new ContextMenu();
        var history = new MenuItem { Header = "提交历史" };
        history.Click += (_, _) => Notice(D.Sent.Count == 0 ? "暂无提交记录" : string.Join("\n", D.Sent.Select(x => $"{x.Key}   {x.Value:g} 已发送")));
        scan.ContextMenu.Items.Add(history);
        if (!scan.IsEnabled || !ScanReady) return Line(scan);
        var time = D.Last == default ? "尚未扫描" : D.Last.Date == DateTime.Today ? $"上次扫描 {D.Last:HH:mm}" : $"上次 {D.Last:MM/dd HH:mm}";
        return Line(scan, T(time, 12, "#BEC0CA"));
    }

    Border ProofCard(Proof f, int index)
    {
        string format = Path.GetExtension(f.File).TrimStart('.').ToUpperInvariant();
        bool pdf = format == "PDF", extra = f.Kind == "其他";
        bool light = SettingsRows.Canvas.Color.R > 150;
        var tint = SettingsRows.Brush(pdf ? (light ? "#B83F3B" : "#FF928B") : (light ? "#1669AC" : "#86C5FF"));
        var glyph = SettingsRows.Icon(pdf ? "\uEA90" : "\uEB9F", tint);
        glyph.FontSize = 19;
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var tag = new TextBlock { Text = format.Length is > 0 and <= 4 ? format : "文件", Foreground = tint,
            FontSize = 11, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        var badge = new Border { Width = 46, Height = 50, CornerRadius = new CornerRadius(9),
            Background = SettingsRows.Brush(pdf ? "#20EF625A" : "#204399EF"), Margin = new Thickness(0, 0, 12, 0),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { glyph, tag } } };
        var title = Head(string.IsNullOrWhiteSpace(f.Description) ? f.Agent : f.Description, 15);
        title.Margin = new Thickness(0, 0, 0, 4);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = TextWrapping.NoWrap;
        title.ToolTip = title.Text;
        var meta = T($"附件 {index:00}  ·  {f.Kind}" + (f.Number.Length >= 4 ? $"  ·  尾号 {f.Number[^4..]}" : ""), 12, "#BEC0CA");
        meta.Margin = new Thickness(0);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, meta } };
        var viewFile = B("查看", () => Launch(f.File));
        var edit = Flat("编辑", () => EditProof(f));
        edit.ToolTip = "编辑类型、说明和金额";
        var remove = Flat("移除", () =>
        {
            if (Ask($"从本月移除附件 {index:00}「{title.Text}」？")) { D.Files.Remove(f); Refresh(); }
        });
        remove.Foreground = SettingsRows.Muted;
        var header = Pair(labels, Line(viewFile, edit, remove));
        header.Children.Insert(1, badge);
        DockPanel.SetDock(badge, Dock.Left);
        var content = new StackPanel { Children = { header } };
        var card = new Border { Background = SettingsRows.Canvas, BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Margin = new Thickness(4, 7, 4, 5), Padding = new Thickness(15, 13, 12, 11), Child = content };
        var price = Input(f.Amount.ToString("F2"), 108);
        var confirm = B(f.Approved ? "✓ 已确认" : extra ? "确认附件" : "确认金额", () =>
        {
            if (extra) { f.Approved = true; Refresh(); return; }
            var n = Money(price.Text);
            if (Ask($"确认费用月份 {M}、有效金额 ¥{n:F2}，并已核对" + (f.Kind == "付款凭证" ? "付款记录？" : "抬头为 " + Company + "？")))
            {
                if (f.TestOnly) throw new Exception("这张图片仅用于测试，请移除后再正式报销。");
                f.Amount = n; f.Approved = true; Refresh();
            }
        }, !f.Approved);
        confirm.Width = 94;
        confirm.Height = 34;
        if (f.Approved) confirm.Foreground = SettingsRows.Brush(light ? "#11754C" : "#92EAC2");
        price.TextChanged += (_, _) =>
        {
            dirty = true;
            confirm.Content = "确认金额";
            confirm.Background = Color("#B5BEFF");
            confirm.Foreground = SettingsRows.Canvas;
        };
        if (!extra && f.Foreign > 0)
        {
            var rate = Input("", 90);
            content.Children.Add(Line(T($"原币 {f.Foreign:F2} × 付款时汇率"), rate,
                B("折算人民币", () => price.Text = decimal.Round(f.Foreign * Money(rate.Text), 2, MidpointRounding.AwayFromZero).ToString("F2"))));
        }
        var note = T(extra ? "仅作说明 · 不计入合计" : f.Note, 12, "#BEC0CA");
        note.Margin = new Thickness(0, 2, 8, 2);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { note } };
        if (!extra && f.Amount == 0 && !f.Approved)
        {
            var retry = Flat("重新识别金额", () => _ = Run(() => RetryAmount(f)));
            retry.HorizontalAlignment = HorizontalAlignment.Left;
            retry.Padding = new Thickness(0, 4, 0, 4);
            left.Children.Add(retry);
        }
        var actions = extra ? Line(confirm) : Line(T("金额  ¥"), price, confirm);
        content.Children.Add(new Border { BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 11, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = Pair(left, actions) });
        return card;
    }

    void Draw(bool revealAttachment = false)
    {
        main = true; dirty = false; body.Children.Clear(); footer.Children.Clear(); footer.Visibility = Past ? Visibility.Collapsed : Visibility.Visible;
        Header();
        var files = Items(M).ToList();
        if (Past) { History(files); return; }
        if (Future) body.Children.Add(Box(T("下月暂存    ·    凭证自动保存在本机，进入该月后才能提交。", 14, "#B5BEFF")));
        else if (catchup) body.Children.Add(Pair(Head("补报上月", 16), Flat("回到本月", () => Switch(Current))));
        else if (DateTime.Today.Day <= 3) body.Children.Add(Flat("补报上月   ›", () => Switch(Current.AddMonths(-1), true)));
        var billable = files.Where(f => f.Kind != "其他").ToList();
        var sum = billable.Sum(f => f.Amount);
        var total = Input(sum.ToString("F2"), 110);
        total.TextChanged += (_, _) => dirty = true;
        int index = 0; var labels = billable.Select((f, i) => $"{i + 1}  {f.Kind} {f.Amount:F2}").ToArray();
        Button? adjust = null; adjust = Selector(labels.FirstOrDefault() ?? "暂无凭证", () => Choose("选择差额归属凭证", labels, index, i => { index = i; adjust!.Content = labels[i] + "    ▾"; }, 2));
        int count = D.Agents.Count(a => a.Skip != M), ready = count - Missing(M);
        double ratio = count > 0 ? (double)ready / count : 0;
        var money = new StackPanel(); money.Children.Add(T("已收集金额", 14, "#BEC0CA"));
        money.Children.Add(Line(Head($"¥{sum:N2}", 32), billable.Count == 0 ? new Border() : Glyph("\uE70F", "修改总额", () => { details = details == "sum" ? null : "sum"; Draw(); })));
        var progress = new StackPanel { Width = 282, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
        progress.Children.Add(Pair(Head($"{ready}/{count} 项已就绪", 14), T($"{ratio:P0}", 15, "#B5BEFF")));
        var tr = new Border { Height = 14, Background = Color("#42434A"), CornerRadius = new CornerRadius(6), Margin = new Thickness(5, 8, 5, 5) };
        tr.Child = new Border { Width = 272 * ratio, HorizontalAlignment = HorizontalAlignment.Left, Background = Color("#B5BEFF"), CornerRadius = new CornerRadius(6) };
        progress.Children.Add(tr); body.Children.Add(Box(Pair(money, new Border { BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = Color("#55565D"), Padding = new Thickness(15, 0, 0, 0), Child = progress }), "#202127", 14));
        if (billable.Count > 0 && details == "sum") Row(T("合计 ¥", 17), total, T("差额计入"), adjust, B("修改总额", () =>
        {
            var change = Money(total.Text) - sum;
            if (files.Count == 0) throw new Exception("请先添加凭证");
            var f = billable[index];
            var value = Adjusted(f.Amount, sum, change + sum);
            if (Ask($"将 {f.Agent} 的有效报销金额调整为 ¥{value:F2}？请确认未超出实际支出。")) { f.Amount = value; f.Approved = false; Refresh(); }
        }));
        if (D.Sent.ContainsKey(M) || catchup) body.Children.Add(T($"缺 {Missing(M)} 项   ·   截止 {new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(2):yyyy-MM-dd}   " + (D.Sent.ContainsKey(M) ? "已提交，再次发送将覆盖整月" : ""), 13, "#FFBF79"));
        foreach (bool paymentProof in new[] { false, true })
        {
            var group = new StackPanel();
            group.Children.Add(Pair(Head(paymentProof ? "默认付款凭证" : "默认发票", 16), Flat("＋ 添加平台", () => NavigateSettings?.Invoke(paymentProof ? Target.Payment : Target.Invoice))));
            body.Children.Add(Box(group, "#1A1B20", 10));
            if (!D.Agents.Any(a => a.PaymentProof == paymentProof)) group.Children.Add(T("暂无平台，请在设置中选择 Agent 和凭证类型。", 13, "#BEC0CA"));
            foreach (var a in D.Agents.Where(x => x.PaymentProof == paymentProof))
            {
                var list = files.Where(x => x.Agent == a.Agent).ToList();
                var upload = B("上传 PDF / 图片", () => PickFile(a));
                upload.AllowDrop = true;
                upload.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0) Read(a, paths[0]); };
                var ok = list.Any(f => f.Kind != "其他") && list.All(f => f.Approved);
                var name = new StackPanel(); var label = Head(a.Agent, 15); label.Margin = new Thickness(6, 4, 6, 0); name.Children.Add(label); name.Children.Add(T(list.Count > 0 ? $"¥{list.Sum(f => f.Effective):N2}" : "—", 13, "#C5C6D1"));
                var icon = new Viewbox { Width = 34, Height = 34, Child = ActivityPanel.SourceIcon(a.Agent), Margin = new Thickness(6) };
                var status = Box(T(a.Skip == M ? "无费用" : ok ? (paymentProof ? "✓ 已上传" : "✓ 已获取") : list.Count > 0 ? "待核对" : "待补充", 15, ok ? "#96EAC5" : "#FFD17A"), ok ? "#20372F" : "#3C3021", 1, 16);
                void Toggle() { details = details == a.Agent ? null : a.Agent; Draw(true); }
                var action = B(details == a.Agent ? "收起" : list.Count > 0 ? "查看" : "上传", Toggle);
                if (list.Count > 0) { action.Background = Brushes.Transparent; action.BorderBrush = SettingsRows.Grip; action.BorderThickness = new Thickness(1); }
                action.Width = 106; action.Height = 38; action.FontSize = 15;
                status.Margin = new Thickness(0, 0, 48, 0); status.VerticalAlignment = VerticalAlignment.Center;
                var ctl = Line(status, action);
                name.Cursor = System.Windows.Input.Cursors.Hand; name.ToolTip = "展开上传、粘贴与本月无费用"; name.MouseLeftButtonUp += (_, _) => Toggle();
                status.MouseLeftButtonUp += (_, _) => Toggle();
                group.Children.Add(new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Color("#33343D"), Padding = new Thickness(5, 4, 5, 4), Child = Pair(Line(icon, name), ctl) });
                if (details != a.Agent) continue;
                var tools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                if (!a.PaymentProof) tools.Children.Add(Flat("复制开票资料", () => Clipboard.SetText(Company + "\n" + D.Tax + "\n" + D.Email)));
                if (a.Skip != M)
                {
                    tools.Children.Add(upload);
                    tools.Children.Add(B("粘贴截图", () =>
                    {
                        if (Clipboard.GetImage() is { } img) _ = Run(() => Import(a, M, ClipboardImage(img)));
                        else Notice("请先复制凭证图片");
                    }));
                }
                if (list.Count == 0) tools.Children.Add(B(a.Skip == M ? "恢复" : "本月无费用", () => { a.Skip = a.Skip == M ? "" : M; Refresh(); }));
                var toolbar = Pair(Head($"附件  ·  {list.Count}", 14), tools);
                toolbar.Margin = new Thickness(2, 6, 2, 4);
                group.Children.Add(toolbar);
                FrameworkElement first = toolbar;
                for (int i = 0; i < list.Count; i++)
                {
                    var attachment = ProofCard(list[i], i + 1);
                    group.Children.Add(attachment);
                    if (i == 0) first = attachment;
                }
                if (revealAttachment) first.Loaded += (_, _) => first.BringIntoView();
            }
        }
        ImportZone();

        var send = B("一键报销", () => Submit(true), true); send.IsEnabled = !Future && !files.Any(f => f.TestOnly) && files.Count > 0 && Missing(M) == 0 && files.All(f => f.Approved); if (!send.IsEnabled) send.Content = Future ? "下月暂存" : files.Any(f => f.TestOnly) ? "请移除测试附件" : files.Count == 0 && Missing(M) == 0 ? "暂无凭证" : Missing(M) == 0 ? "待确认金额" : $"一键报销 · 缺{Missing(M)}项"; send.Width = 170; send.Height = 42; send.FontSize = 15;
        var preview = B("预览邮件", () => Submit(false)); preview.BorderThickness = new Thickness(1); preview.BorderBrush = SettingsRows.Grip; preview.Background = Brushes.Transparent; preview.Width = 116; preview.Height = 42; preview.FontSize = 15; footer.Children.Add(new Border { Child = Pair(ScanControl(), Line(preview, send)), BorderBrush = SettingsRows.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 0) });
        if (D.Sent.ContainsKey(M) && D.ReplyHost != "") footer.Children.Add(Pair(T(D.Replies.GetValueOrDefault(M, "未匹配到回复")), B("检查报销回复", () => _ = Run(Replies))));
        if (!Future && D.Status != "" && D.Status != "设置已保存" && !D.Status.Contains("host name"))
        {
            var status = T(D.Status, 12, "#B5BEFF");
            status.TextWrapping = TextWrapping.NoWrap;
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            status.ToolTip = D.Status;
            footer.Children.Add(status);
        }
    }
    void Read(Claim a, string path) => _ = Run(async () => await Import(a, M, await File.ReadAllBytesAsync(path)));


    static bool PreviewMail(string sender, string recipient, string text, string[] names, bool confirm)
    {
        var panel = new StackPanel();
        string title = confirm ? "确认发送整月报销邮件" : "报销邮件预览";
        var dialog = Card(title, panel, true);
        dialog.Width = Math.Min(620, SystemParameters.WorkArea.Width - 16);
        var envelope = SettingsRows.Icon("\uE715", SettingsRows.Accent);
        envelope.FontSize = 18;
        envelope.Margin = new Thickness(4, 0, 4, 0);
        panel.Children.Add(Pair(Line(envelope, Head(title, 16)), CloseControl(dialog)));

        var mail = new StackPanel();
        var subject = Head(MailSubject, 22);
        subject.Margin = new Thickness(2, 0, 0, 12);
        mail.Children.Add(subject);
        void Address(string label, string value)
        {
            var key = T(label, 13, "#BEC0CA");
            key.Width = 66;
            key.Margin = new Thickness(2, 4, 0, 4);
            var address = T(string.IsNullOrWhiteSpace(value) ? "未配置" : value, 14);
            address.Margin = new Thickness(0, 4, 0, 4);
            if (string.IsNullOrWhiteSpace(value)) address.Foreground = WarningInk;
            mail.Children.Add(new DockPanel { Children = { key, address } });
        }
        Address("发件人", sender);
        Address("收件人", recipient);
        void Divider() => mail.Children.Add(new Border { Height = 1, Background = SettingsRows.Rule, Margin = new Thickness(0, 14, 0, 14) });
        Divider();
        var clip = SettingsRows.Icon("\uE723", SettingsRows.Muted);
        clip.Margin = new Thickness(2, 0, 2, 0);
        mail.Children.Add(Line(clip, T(names.Length == 0 ? "暂无附件" : $"附件（{names.Length}）", 13, "#BEC0CA")));
        if (names.Length > 0)
        {
            var attachments = new StackPanel();
            foreach (string name in names)
            {
                bool pdf = name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
                bool light = SettingsRows.Canvas.Color.R > 150;
                var tint = SettingsRows.Brush(pdf ? (light ? "#B83F3B" : "#FF928B") : (light ? "#1669AC" : "#86C5FF"));
                var icon = SettingsRows.Icon(pdf ? "\uEA90" : "\uEB9F", tint);
                icon.FontSize = 20;
                icon.Margin = new Thickness(4, 0, 10, 0);
                var filename = T(name, 13);
                filename.Margin = new Thickness(0, 4, 4, 4);
                var file = Box(new DockPanel { Children = { icon, filename } }, "#1C1D22", 7, 8);
                file.Margin = new Thickness(0, 5, 5, 1);
                attachments.Children.Add(file);
            }
            mail.Children.Add(new ScrollViewer { Content = attachments, MaxHeight = 175,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly });
        }
        Divider();
        var body = T(text, 15);
        body.LineHeight = 27;
        body.Margin = new Thickness(2, 0, 2, 4);
        mail.Children.Add(body);
        panel.Children.Add(Box(mail, "#1D1E24", 18, 12));

        var actions = Line();
        if (confirm) actions.Children.Add(B("取消", dialog.Close, false, true));
        var done = B(confirm ? "确认发送" : "关闭预览", () => dialog.DialogResult = true, confirm, !confirm);
        done.MinWidth = 106;
        done.Height = 36;
        actions.Children.Add(done);
        var footer = Pair(T(confirm ? "请核对收件人、附件和金额" : "仅预览，不会发送邮件", 12, "#BEC0CA"), actions);
        footer.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(footer);
        return dialog.ShowDialog() == true;
    }

    void EditProof(Proof f)
    {
        string kind = f.Kind;
        var panel = new StackPanel();
        var w = Card("附件设置", panel, true);
        panel.Children.Add(Pair(Head(f.Agent + " · 附件设置", 18), CloseControl(w)));
        var description = Input(f.Description, 270);
        var price = Input(f.Amount.ToString("F2"), 145);
        var amountRow = Pair(T("有效报销金额（元）"), price);
        var info = T("", 13, "#BEC0CA");
        var types = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        void Select(string selected)
        {
            kind = selected; types.Children.Clear();
            foreach (var value in new[] { "发票", "付款凭证", "其他" }) types.Children.Add(B(value, () => Select(value), kind == value));
            amountRow.Visibility = kind == "其他" ? Visibility.Collapsed : Visibility.Visible;
            info.Text = kind switch { "其他" => "导出为 JPG，仅作说明，不计入合计。", "发票" => "导出为 PDF，请核对公司抬头及金额。", _ => "导出为 JPG，请核对实际人民币扣款。" };
        }
        Select(kind);
        panel.Children.Add(types);
        panel.Children.Add(info);
        panel.Children.Add(Pair(T("附件说明"), description));
        panel.Children.Add(amountRow);
        panel.Children.Add(Line(B("查看原件", () => Launch(f.File)), B("保存修改", () =>
        {
            var desc = description.Text.Trim();
            if (desc.Length is 0 or > 60 || desc.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || desc.Contains('【') || desc.Contains('】')) throw new Exception("请填写有效说明，不含【】或文件名特殊字符。");
            if (kind != "其他") f.Amount = Money(price.Text);
            f.Description = desc; f.Kind = kind; f.Approved = false; w.Close(); Refresh();
        }, true)));
        w.ShowDialog();
    }

    void Submit(bool send)
    {
        var m = M;
        var files = Items(m).ToList();
        var (bodyText, names) = Describe(m, files);
        if (dirty) throw new Exception("请先应用金额修改");
        if (!send) { PreviewMail(D.From, To, bodyText, names, false); return; }
        if (Future || Past) throw new Exception("仅本月或补报期内的上月凭证可以提交");
        if (D.From == "" || D.Smtp == "" || D.Password == "" || To == "") throw new Exception("请先配置报销接收邮箱和发送邮箱。");
        if (m != Key(DateTime.Now) && m != Key(DefaultMonth)) throw new Exception("不在报销期内，请联系财务");
        if (files.Any(f => f.TestOnly)) throw new Exception("请先移除测试用截图，避免误发给财务。");
        if (Missing(m) > 0 || files.All(f => f.Kind == "其他") || files.Any(f => !f.Approved)) throw new Exception("请补齐并确认每笔金额");
        if (!PreviewMail(D.From, To, bodyText, names, true)) return;
        _ = Run(async () =>
        {
            var message = await BuildMail(To, m, files);
            using var client = new MailKit.Net.Smtp.SmtpClient();
            await client.ConnectAsync(D.Smtp, 465, true);
            await client.AuthenticateAsync(D.From, await Reveal(D.Password));
            await client.SendAsync(message);
            D.Sent[m] = DateTime.Now; D.Replies.Remove(m); D.Status = "已发送，等待财务回复"; Save();
            await client.DisconnectAsync(true);
        });
    }


    internal enum Target { Mail, Invoice, Payment }
    internal static Action<Target>? NavigateSettings;
    internal static FrameworkElement SettingsPage(out Action<Target> navigate)
    {
        var body = new StackPanel();
        var panels = new[] { body, new StackPanel(), new StackPanel() };
        var page = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, PanningMode = PanningMode.VerticalOnly };
        var tabs = SettingsRows.Choices(0, i => { page.Content = panels[i]; page.ScrollToTop(); }, "邮箱与提醒", "报销平台", "环境检测");
        tabs.MinHeight = 42;
        tabs.Margin = new Thickness(0, 0, 0, 12);
        page.Padding = new Thickness(0, 4, 8, 16);
        DockPanel.SetDock(tabs, Dock.Top);

        var saved = new StackPanel(); var state = T("", 14, "#9EE2C7"); state.Visibility = Visibility.Collapsed;
        void Refresh() { Save(); Update(); if (view?.dirty == false) view.Draw(); state.Visibility = Visibility.Visible; state.Text = "设置已保存"; ListAgents(); }
        panels[2].Children.Add(SettingsRows.Row("报销环境", B("一键检测与安装", Check, true)));
        panels[2].Children.Add(Pair(T(Chinese() != null ? "✓  中文 OCR 可用     ·     PDF 识别已内置" : "缺少中文 OCR     ·     可手动填写", 13, "#A9DFC7"), new Border())); body.Children.Add(state);
        static TextBox Input(string value, int width) => new() { Text = value, Width = width, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        var email = Input(D.Email, 280); var from = Input(D.From, 280); var recipient = Input(To, 280);
        var host = Input(D.Host, 280); var smtp = Input(D.Smtp, 280); var reply = Input(D.ReplyHost, 280); var tax = Input(D.Tax, 280);
        var secret = new PasswordBox(); var pass = new PasswordBox();
        foreach (var field in new[] { secret, pass }) { field.Width = 280; field.Margin = new Thickness(4); field.VerticalContentAlignment = VerticalAlignment.Center; }
        static string Server(string address, bool send)
        {
            var domain = address.Trim().Split('@').Last().ToLowerInvariant();
            if (domain == "hd123.com") return send ? "smtphz.qiye.163.com" : "imaphz.qiye.163.com";
            var suffix = domain switch
            {
                "qq.com" or "foxmail.com" => "qq.com",
                "163.com" or "126.com" or "yeah.net" or "gmail.com" => domain,
                _ => ""
            };
            return suffix == "" ? "" : (send ? "smtp." : "imap.") + suffix;
        }
        Border Field(string title, string hint, FrameworkElement input)
        {
            input.VerticalAlignment = VerticalAlignment.Center; var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            label.Children.Add(Head(title, 14)); if (hint != "") label.Children.Add(T(hint, 12, "#BEC0CA"));
            return new Border { Child = Pair(label, input), Margin = new Thickness(5, 5, 5, 5) };
        }
        var addresses = SettingsRows.Group(body, "邮箱用途");
        addresses.Children.Add(Field("扫描发票的邮箱", "收取平台发来的 PDF 或图片发票", email));
        addresses.Children.Add(Field("报销接收的邮箱", "公司受理报销的地址，无需授权码", recipient));
        addresses.Children.Add(Field("发送报销的邮箱", "用于发送报销邮件的员工账号", from));
        Grid Mask(PasswordBox field, Func<bool> saved)
        {
            var overlay = T("••••••••    已保存", 13, "#BEC0CA"); overlay.IsHitTestVisible = false; overlay.Margin = new Thickness(16, 0, 0, 0);
            var grid = new Grid { Children = { field, overlay } };
            void Sync() => overlay.Visibility = saved() && !field.IsKeyboardFocused && field.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            field.PasswordChanged += (_, _) => Sync(); field.IsKeyboardFocusWithinChanged += (_, _) => Sync();
            foreach (var entry in new[] { email, from, host, smtp }) entry.TextChanged += (_, _) => Sync();
            field.Loaded += (_, _) => Sync(); Sync(); return grid;
        }
        var scanAuth = Field("扫描邮箱授权码", "点击可更换，留空保留原值", Mask(secret, () => D.Secret != "" && email.Text == D.Email && host.Text == D.Host));
        var sendAuth = Field("发送邮箱授权码", "点击可更换，留空保留原值", Mask(pass, () => D.Password != "" && from.Text == D.From && smtp.Text == D.Smtp));
        var inServer = Field("收件服务器", "IMAP · SSL 993", host);
        var outServer = Field("发件服务器", "SMTP · SSL 465", smtp);
        addresses.Children.Add(scanAuth);
        addresses.Children.Add(sendAuth);
        var links = new WrapPanel { Margin = new Thickness(5, 0, 5, 0) };
        links.Children.Add(T("获取授权码", 12, "#BEC0CA"));
        foreach (var provider in Island.Core.MailAuthorization.Providers)
        {
            var logo = new DrawingGroup();
            foreach (var (color, path) in provider.Icon)
                logo.Children.Add(new GeometryDrawing((Brush)new BrushConverter().ConvertFromString(color)!, null, Geometry.Parse(path)));
            logo.Freeze();
            var button = Flat(provider.Name, () => Process.Start(new ProcessStartInfo(provider.Url) { UseShellExecute = true }));
            button.Padding = new Thickness(5, 5, 5, 5);
            button.ToolTip = provider.Hint;
            System.Windows.Automation.AutomationProperties.SetName(button, provider.Name + "获取授权码");
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Image { Source = new DrawingImage(logo), Width = 24, Height = 17, Margin = new Thickness(0, 0, 5, 0) },
                    new TextBlock { Text = provider.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            links.Children.Add(button);
        }
        addresses.Children.Add(links);
        addresses.Children.Add(inServer);
        addresses.Children.Add(outServer);
        bool same() => email.Text.Trim() != "" && string.Equals(email.Text.Trim(), from.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        void ShowFields()
        {
            scanAuth.Visibility = email.Text.Trim() == "" ? Visibility.Collapsed : Visibility.Visible;
            sendAuth.Visibility = from.Text.Trim() == "" || same() ? Visibility.Collapsed : Visibility.Visible;
            links.Visibility = scanAuth.Visibility == Visibility.Visible ? Visibility.Visible : sendAuth.Visibility;
            inServer.Visibility = email.Text.Trim() != "" && (Server(email.Text, false) == "" || host.Text != Server(email.Text, false)) ? Visibility.Visible : Visibility.Collapsed;
            outServer.Visibility = from.Text.Trim() != "" && (Server(from.Text, true) == "" || smtp.Text != Server(from.Text, true)) ? Visibility.Visible : Visibility.Collapsed;
        }
        email.TextChanged += (_, _) => { host.Text = Server(email.Text, false); secret.Clear(); ShowFields(); };
        from.TextChanged += (_, _) => { smtp.Text = Server(from.Text, true); reply.Clear(); pass.Clear(); ShowFields(); }; ShowFields();
        var extra = new StackPanel { Visibility = Visibility.Collapsed };
        extra.Children.Add(Field("回复跟踪服务器", "选填 · 发件账号对应的 IMAP 主机", reply));
        extra.Children.Add(Field("纳税人识别号", "选填 · 用于复制开票资料", tax));
        var more = Flat("更多选项  ▾", () => extra.Visibility = extra.IsVisible ? Visibility.Collapsed : Visibility.Visible);
        more.HorizontalAlignment = HorizontalAlignment.Left; body.Children.Add(more); body.Children.Add(extra);
        ComboBox Pick(string values, int index) => new() { ItemsSource = values.Split('|'), SelectedIndex = index };
        var mode = Pick("按小时|每天|每周", D.Mode);
        int h = D.Hours; var t = D.Time;
        Button? hours = null; hours = Selector($"{h} 小时", () => Choose("扫描间隔", Enumerable.Range(1, 168).Select(x => x + " 小时").ToArray(), h - 1, i => { h = i + 1; hours!.Content = h + " 小时    ▾"; }));
        var time = Clock((int)t.TotalMinutes, x => t = TimeSpan.FromMinutes(x));
        var reminders = (int[])D.Reminders.Clone();
        var days = Enumerable.Range(0, 7).Select(i => new CheckBox { Content = "日一二三四五六"[i].ToString(), IsChecked = (D.Day & (1 << i)) != 0 }).ToArray();
        var schedule = new StackPanel();
        var week = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        foreach (var d in days.Skip(1).Append(days[0]))
        {
            var button = B(d.Content.ToString()!, () => d.IsChecked = d.IsChecked != true, d.IsChecked == true);
            button.Height = 34;
            button.Click += (_, _) =>
            {
                button.Background = d.IsChecked == true ? Color("#B5BEFF") : SettingsRows.Hover;
                button.Foreground = d.IsChecked == true ? SettingsRows.Canvas : SettingsRows.Ink;
            };
            week.Children.Add(button);
        }
        var intervalRow = Pair(T("间隔小时"), hours);
        var timeRow = Pair(T("扫描时间"), time);
        schedule.Children.Add(week);
        schedule.Children.Add(intervalRow);
        schedule.Children.Add(timeRow);
        void Plan(int i)
        {
            mode.SelectedIndex = i;
            week.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed;
            intervalRow.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed;
            timeRow.Visibility = i == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        Plan(D.Mode); SettingsRows.Section(body, "扫描频率"); body.Children.Add(SettingsRows.Choices(D.Mode, Plan, "按小时", "每天", "每周")); body.Children.Add(Box(schedule));
        var timing = SettingsRows.Group(body, "截止提醒");
        for (int row = 0; row < 2; row++)
        {
            var i = row * 2;
            timing.Children.Add(SettingsRows.Row(row == 0 ? "提前一天   ·   次月 2 日" : "截止当天   ·   次月 3 日", Line(Clock(reminders[i], x => reminders[i] = x), Clock(reminders[i + 1], x => reminders[i + 1] = x)), true));
        }
        var save = B("保存邮箱与计划", () =>
        {
            if (mode.SelectedIndex == 2 && !days.Any(x => x.IsChecked == true)) throw new Exception("请选择扫描星期");
            if (reminders[0] >= reminders[1] || reminders[2] >= reminders[3]) throw new Exception("第二次提醒应晚于第一次提醒。");
            foreach (var field in new[] { email, recipient, from }) if (field.Text != "" && (!MailboxAddress.TryParse(field.Text, out var box) || box.Address != field.Text || !field.Text.Contains('@'))) throw new Exception("请检查邮箱地址：" + field.Text);
            if (reply.Text != "" && !ValidHost(reply.Text)) throw new Exception("请填写回复跟踪服务器域名或留空。");
            if (recipient.Text == "") throw new Exception("请填写公司的报销接收邮箱。");
            if (email.Text != "" && !ValidHost(host.Text)) throw new Exception("请填写 IMAP 服务器域名，不要填写端口号（993）。");
            if (from.Text != "" && !ValidHost(smtp.Text)) throw new Exception("请填写 SMTP 服务器域名，不要填写端口号（465）。");
            if (email.Text != "" && secret.Password == "" && (D.Secret == "" || email.Text != D.Email || host.Text != D.Host)) throw new Exception("请填写扫描邮箱授权码。");
            if (from.Text != "" && pass.Password == "" && (!same() || from.Text == D.From && smtp.Text != D.Smtp && secret.Password == "") && (D.Password == "" || from.Text != D.From || smtp.Text != D.Smtp || reply.Text != D.ReplyHost)) throw new Exception("请重新填写邮箱授权码。");
            if (same() && secret.Password == "" && (from.Text != D.From || smtp.Text != D.Smtp || reply.Text != D.ReplyHost)) throw new Exception("服务器或账号已变更，请重新输入扫描邮箱授权码。");
            _ = Run(async () =>
            {
                var s = secret.Password != "" ? await Protect(secret.Password) : D.Secret;
                var p = same() ? s : pass.Password != "" ? await Protect(pass.Password) : D.Password;
                D.Recipient = recipient.Text; D.Reminders = reminders; D.Status = "";
                D.Secret = email.Text == "" ? "" : s; D.Password = from.Text == "" ? "" : p;
                D.Email = email.Text; D.Host = host.Text; D.From = from.Text; D.Smtp = smtp.Text; D.ReplyHost = reply.Text; D.Tax = tax.Text;
                D.Mode = mode.SelectedIndex; D.Day = days.Select((d, i) => d.IsChecked == true ? 1 << i : 0).Sum(); D.Hours = h; D.Time = t; state.Visibility = Visibility.Visible; state.Text = "设置已保存"; secret.Clear(); pass.Clear();
            });
        }, true);
        save.Height = 38; body.Children.Add(Pair(T("主页与刘海屏持续提醒", 13, "#BEC0CA"), save));
        body = panels[1]; var names = AgentInventory.Tools.Select(x => x.Id == "Claude" ? "Claude Code" : x.Id).Concat(new[] { "Gemini", "Orca", "Paseo" }).Concat(D.Agents.Select(x => x.Agent)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var agent = Pick(string.Join("|", names), 0);
        var kind = Pick("发票|付款凭证", 0);
        var sender = Input("", 275); var keywords = Input("", 275);
        var extraRules = new StackPanel(); var fields = new StackPanel { Visibility = Visibility.Collapsed };
        var toggle = Flat("辅助匹配（可选）  ▾", () => fields.Visibility = fields.IsVisible ? Visibility.Collapsed : Visibility.Visible);
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        extraRules.Children.Add(toggle); extraRules.Children.Add(fields);
        fields.Children.Add(Field("发件地址", "标题含发票或 Invoice 时按完整地址匹配", sender));
        fields.Children.Add(Field("主题关键词", "任一词命中即可，用逗号分隔", keywords));
        void SyncRules()
        {
            extraRules.Visibility = kind.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = sender.Text.Trim() != "" || keywords.Text.Trim() != "" ? "辅助匹配 · 已填写  ▾" : "辅助匹配（可选）  ▾";
        }
        kind.SelectionChanged += (_, _) => SyncRules();

        int defaultKind = 0;
        void Select()
        {
            var a = D.Agents.Find(x => x.Agent == (string)agent.SelectedItem);
            kind.SelectedIndex = a == null ? defaultKind : a.PaymentProof ? 1 : 0;
            sender.Text = a?.Sender ?? ""; keywords.Text = a?.Keywords ?? ""; fields.Visibility = Visibility.Collapsed; SyncRules();
        }
        agent.SelectionChanged += (_, _) => Select(); Select();
        var gallery = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        var search = Input("", 280); var chosen = Head((string)agent.SelectedItem, 15);
        const int pageSize = 8;
        int currentPage = 0;
        var counter = T("", 12, "#BEC0CA");
        var previous = Flat("上一页", () => { });
        var next = Flat("下一页", () => { });
        previous.Click += (_, _) => { currentPage--; Gallery(); };
        next.Click += (_, _) => { currentPage++; Gallery(); };
        void Gallery(bool reveal = false)
        {
            chosen.Text = "当前平台    " + agent.SelectedItem; gallery.Children.Clear();
            var matches = names.Where(x => x.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            int pages = Math.Max(1, (matches.Length + pageSize - 1) / pageSize);
            if (reveal) currentPage = Array.IndexOf(matches, (string)agent.SelectedItem) / pageSize;
            currentPage = Math.Clamp(currentPage, 0, pages - 1);
            counter.Text = $"{currentPage + 1} / {pages}";
            previous.IsEnabled = currentPage > 0;
            next.IsEnabled = currentPage + 1 < pages;
            if (matches.Length == 0) gallery.Children.Add(T("没有匹配的 Agent"));
            foreach (var label in matches.Skip(currentPage * pageSize).Take(pageSize))
            {
                bool selected = label == (string)agent.SelectedItem;
                var tile = B("", () => agent.SelectedItem = label);
                tile.Background = selected ? SettingsRows.Selection : SettingsRows.Field;
                var stack = new StackPanel();
                var icon = new Viewbox { Width = 32, Height = 32, Child = label is "Gemini" or "Orca" or "Paseo" ? T(label == "Gemini" ? "✦" : label[..1], 20, "#B5BEFF") : ActivityPanel.SourceIcon(label) };
                var title = T(label, 12); title.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(icon); stack.Children.Add(title);
                var card = new Grid { Width = 100 }; card.Children.Add(stack);
                if (selected)
                {
                    var mark = T("✓", 14, "#B5BEFF"); mark.HorizontalAlignment = HorizontalAlignment.Right; mark.VerticalAlignment = VerticalAlignment.Top; mark.Margin = new Thickness(2); card.Children.Add(mark);
                }
                tile.Content = card; tile.Padding = new Thickness(4); tile.Height = 78;
                tile.BorderBrush = selected ? Color("#B5BEFF") : SettingsRows.Rule;
                tile.BorderThickness = new Thickness(selected ? 2 : 1); gallery.Children.Add(tile);
            }
        }
        search.TextChanged += (_, _) => { currentPage = 0; Gallery(); };
        agent.SelectionChanged += (_, _) => Gallery(true);
        Gallery();
        SettingsRows.Section(body, "选择平台");
        search.Width = 245;
        body.Children.Add(SettingsRows.Row($"搜索 Agent（共 {names.Length} 项）", search));
        body.Children.Add(Box(gallery));
        var pagination = Pair(chosen, Line(previous, counter, next));
        pagination.Margin = new Thickness(0, 2, 0, 8);
        body.Children.Add(pagination);
        var typeLine = SettingsRows.Choices(kind.SelectedIndex, i => kind.SelectedIndex = i, "发票", "付款凭证"); typeLine.Width = 260;
        agent.SelectionChanged += (_, _) => SettingsRows.SelectChoice(typeLine, kind.SelectedIndex); body.Children.Add(SettingsRows.Row("新增附件默认类型", typeLine)); body.Children.Add(T("发票和付款凭证均支持 PDF 和图片，发票也可从邮箱自动收取。", 12, "#BEC0CA")); body.Children.Add(extraRules); var addAgent = B("添加 / 更新", () =>
        {
            var name = (string)agent.SelectedItem;
            var a = D.Agents.Find(x => x.Agent == name) ?? new Claim { Agent = name };

            var address = sender.Text.Trim();
            if (kind.SelectedIndex == 0 && address != "" && (!MailboxAddress.TryParse(address, out var mailbox) || mailbox.Address != address || !address.Contains('@'))) throw new Exception("请填写完整发件地址，或留空。");
            a.PaymentProof = kind.SelectedIndex == 1;
            a.Sender = a.PaymentProof ? "" : address; a.Keywords = a.PaymentProof ? "" : keywords.Text.Trim();
            SyncRules();
            if (!D.Agents.Contains(a)) D.Agents.Add(a); chosen.Text = "已保存    " + a.Agent;
            Refresh();
        }, true); addAgent.Height = 41; addAgent.FontSize = 15; body.Children.Add(addAgent);
        body.Children.Add(saved);
        void ListAgents()
        {
            saved.Children.Clear();
            foreach (var a in D.Agents) saved.Children.Add(Box(Line(new Viewbox { Width = 30, Height = 30, Child = ActivityPanel.SourceIcon(a.Agent) }, B(a.Agent, () => agent.SelectedItem = a.Agent), T(a.PaymentProof ? "付款凭证" : "发票"), B("删除", () =>
            {
                if (D.Files.Any(f => f.Agent == a.Agent)) throw new Exception("存在关联凭证");
                D.Agents.Remove(a); Refresh();
            }))));
        }
        navigate = target =>
        {
            bool platform = target != Target.Mail;
            SettingsRows.SelectChoice(tabs, platform ? 1 : 0);
            if (platform)
            {
                defaultKind = target == Target.Payment ? 1 : 0;
                search.Clear();
                int available = Array.FindIndex(names, name => !D.Agents.Any(a => a.Agent == name));
                if (available >= 0) agent.SelectedIndex = available;
                Select();
                SettingsRows.SelectChoice(typeLine, kind.SelectedIndex);
                Gallery(true);
            }
            page.ScrollToTop();
        };
        ListAgents(); return new DockPanel { Background = SettingsRows.Canvas, Children = { tabs, page } };
    }
}
