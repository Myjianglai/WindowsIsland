using System;
using System.IO;
using Island.App.Persistence;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Text.Json;
using System.Security.Cryptography;
using MailKit;
using MailKit.Search;
using MimeKit;
namespace Island.App.UI;

internal sealed class Claim
{
    public string Agent { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("Overseas")]
    public bool PaymentProof { get; set; }
    public string Sender { get; set; } = "";
    public string Keywords { get; set; } = "";
    public string Skip { get; set; } = "";
}
internal sealed class Proof
{
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal Effective => Kind == "其他" ? 0 : Amount;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool TestOnly => Note.Contains("非 AI 发票");
    public string Month { get; set; } = "";
    public string Agent { get; set; } = "";
    public string File { get; set; } = "";
    public string Number { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal Foreign { get; set; }
    public string Note { get; set; } = "";
    public bool Approved { get; set; }
}
internal sealed class ClaimData
{
    public string ProofFolder { get; set; } = "";
    public string Recipient { get; set; } = "aitoken@hd123.com";
    public int[] Reminders { get; set; } = [540, 1050, 540, 1050];
    public List<Claim> Agents { get; set; } = [];
    public List<Proof> Files { get; set; } = [];
    public string Email { get; set; } = ""; public string Secret { get; set; } = "";
    public string Host { get; set; } = "";
    public string From { get; set; } = "";
    public string ReplyHost { get; set; } = "";
    public Dictionary<string, string> Replies { get; set; } = [];
    public string Smtp { get; set; } = "";
    public string Password { get; set; } = "";
    public string Tax { get; set; } = "";
    public int Mode { get; set; }
    public int Hours { get; set; } = 6;
    public int Day { get; set; } = 2;
    public TimeSpan Time { get; set; } = TimeSpan.FromHours(10);
    public DateTime Last { get; set; }
    public string Alert { get; set; } = "";
    public Dictionary<string, DateTime> Sent { get; set; } = [];
    public string Status { get; set; } = "";
}
internal sealed partial class Reimbursement
{
    const string Company = "上海海鼎信息工程股份有限公司"; static string To => D.Recipient;
    static readonly string Root = IslandStorage.Claims(LocalDataStore.DirectoryPath);
    static readonly string Config = Path.Combine(Root, "data.json");
    static ClaimData Load()
    {
        if (!File.Exists(Config)) return new();
        try
        {
            var data = JsonSerializer.Deserialize<ClaimData>(File.ReadAllText(Config))!;
            bool relocated = false;
            foreach (var f in data.Files)
            {
                var folder = data.ProofFolder == "" ? Root : data.ProofFolder;
                try
                {
                    var resolved = ProofStorage.Resolve(folder, f.Month, f.File);
                    relocated |= resolved != f.File;
                    f.File = resolved;
                }
                catch (Exception ex) { f.File = Path.Combine(folder, Path.GetFileName(f.File)); storageError = "凭证归档未完成。" + ex.Message; }
                if (f.Kind == "") f.Kind = f.TestOnly || data.Agents.Any(a => a.Agent == f.Agent && a.PaymentProof) ? "付款凭证" : "发票";
                if (f.Description == "") f.Description = f.TestOnly ? "付款测试" : f.Agent + (f.Kind == "发票" ? "服务费" : "付款");
            }
            if (data.Email.EndsWith("@hd123.com", StringComparison.OrdinalIgnoreCase) && data.Host is "993" or "995" or "") { data.Host = "imaphz.qiye.163.com"; data.Last = default; }
            if (data.From.EndsWith("@hd123.com", StringComparison.OrdinalIgnoreCase) && data.Smtp is "995" or "465" or "993" or "") data.Smtp = "smtphz.qiye.163.com";
            if (relocated && storageError == "")
            {
                try { WriteIndex(data); }
                catch (Exception ex) { storageError = "凭证索引更新失败。" + ex.Message; }
            }
            return data;
        }
        catch { damaged = true; storageError = "配置损坏，请检查 " + Config; return new() { Status = storageError }; }
    }
    static string storageError = "";
    static bool damaged;
    internal static readonly ClaimData D = Load();
    internal static string ProofRoot => D.ProofFolder == "" ? Root : D.ProofFolder;
    internal static string StorageError => storageError;
    internal static async Task<int> MoveProofs(string target)
    {
        if (busy || storageError != "") throw new IOException(storageError != "" ? storageError : "报销处理中，请稍后重试。");
        var source = ProofRoot;
        if (IslandStorage.Same(source, target)) return 0;
        ProofStorage.Validate(target, source, LocalDataStore.DirectoryPath, Root, IslandStorage.Pending);
        busy = true;
        try
        {
            var snapshot = D.Files.Select(f => (item: f, file: f.File)).ToArray();
            var copies = await Task.Run(() => ProofStorage.Copy(source, target, snapshot.Select(p => p.file)));
            if (!D.Files.SequenceEqual(snapshot.Select(p => p.item))) throw new IOException("凭证列表已变化，请重试。");
            var previous = D.ProofFolder;
            try
            {
                D.ProofFolder = target;
                foreach (var p in snapshot) p.item.File = copies[p.file];
                Save();
            }
            catch
            {
                D.ProofFolder = previous;
                foreach (var p in snapshot) p.item.File = p.file;
                throw;
            }
            return await Task.Run(() => ProofStorage.RemoveOriginals(copies));
        }
        finally { busy = false; }
    }
    internal static bool busy;
    internal static void Save() => WriteIndex(D);
    static void WriteIndex(ClaimData data)
    {
        if (damaged) throw new IOException(storageError);
        Directory.CreateDirectory(Root);
        File.WriteAllText(Config + ".tmp", JsonSerializer.Serialize(data));
        File.Move(Config + ".tmp", Config, true);
    }
    internal static string Key(DateTime day) => day.ToString("yyMM");
    static DateTime DefaultMonth => DateTime.Today.Day <= 3 ? DateTime.Today.AddMonths(-1) : DateTime.Today;
    static IEnumerable<Proof> Items(string m) => D.Files.Where(f => f.Month == m);
    internal static int Missing(string m) => D.Agents.Count(a => a.Skip != m && !Items(m).Any(f => f.Agent == a.Agent && f.Kind != "其他" && f.Approved));
    internal static string Reminder()
    {
        var t = DateTime.Now;
        var m = Key(t.AddMonths(-1));
        if (t.Day < 2 || t.Day > 3 || D.Sent.ContainsKey(m) || D.Agents.All(a => a.Skip == m)) return "";
        var n = Missing(m);
        return (t.Day == 2 ? "明天截止" : "今天截止") + " · " + (n > 0 ? $"缺 {n} 项凭证" : Items(m).Any(f => !f.Approved) ? "待核对" : "待报销");
    }
    internal static bool Reimbursed(string month)
    {
        if (!D.Replies.TryGetValue(month, out var reply)) return false;
        // Replies stores the arrival time, two spaces and the original message.
        var separator = reply.IndexOf("  ", StringComparison.Ordinal);
        if (separator >= 0 && DateTime.TryParse(reply[..separator], out _)) reply = reply[(separator + 2)..];
        var first = reply.TrimStart().Split(['\r', '\n'], 2)[0].Trim();
        return Regex.IsMatch(first, @"^(?:(?:AI\s*Token\s*)?报销(?:状态|结果)?[：:]\s*)?(已报销|报销完成|报销成功|已完成报销)[。！!]?$", RegexOptions.IgnoreCase);
    }
    internal static decimal ReadMoney(string text)
    {
        text = Regex.Replace(text, @"\s|,|，", "").Replace('．', '.').Replace('·', '.').Replace('。', '.');
        foreach (var pattern in new[] { @"(?:实付金额|实际支付|人民币入账)[:：]?(?:人民币|CNY)?[￥¥]?(\d{1,8}\.\d{2})(?!\d)", @"(?:小写[）)]?|人民币入账|人民币金额|实付金额|实际支付|支付金额|扣款金额|入账金额|交易金额|价税合计)[:：]?(?:人民币|CNY)?[￥¥]?(\d{1,8}\.\d{2})(?!\d)", @"(?:￥|¥|CNY|人民币)(\d{1,8}\.\d{2})(?!\d)" })
        {
            var values = Regex.Matches(text, pattern).Select(x => x.Groups[1].Value).Distinct().ToArray();
            if (values.Length == 1 && decimal.TryParse(values[0], System.Globalization.CultureInfo.InvariantCulture, out var amount)) return amount;
            if (values.Length > 1) return 0;
        }
        return 0;
    }
    static string Format(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith("%PDF-"u8)) return ".pdf";
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return ".jpg";
        if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (bytes.AsSpan().StartsWith("BM"u8)) return ".bmp";
        throw new InvalidDataException("请选择 PDF、JPG、PNG 或 BMP 文件。");
    }
    static bool SupportedAttachment(MimePart x)
    {
        if (x.ContentType.MimeType == "application/pdf" || x.FileName?.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) == true) return true;
        return x.IsAttachment && (x.ContentType.MimeType is "image/jpeg" or "image/png" or "image/bmp" ||
            Regex.IsMatch(x.FileName ?? "", @"\.(jpe?g|png|bmp)$", RegexOptions.IgnoreCase));
    }

    internal static async Task RetryAmount(Proof f)
    {
        if (f.Approved || f.Amount != 0) return;
        var (text, amount) = await Recognize(f.File, f.File.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (amount > 0 && !f.Approved && f.Amount == 0 &&
            (!Regex.IsMatch(text, @"USD|\$|€|GBP|£", RegexOptions.IgnoreCase) || Regex.IsMatch(text, "人民币|CNY|￥|¥"))) f.Amount = amount;
        D.Status = f.Amount > 0 ? "已重新识别，请核对金额和凭证类型" : "未识别唯一人民币金额，请手动核对。";
    }
    internal static async Task Import(Claim a, string m, byte[] bytes)
    {
        Directory.CreateDirectory(Root);
        var extension = Format(bytes);
        bool pdf = extension == ".pdf";
        if (!pdf) _ = Decode(bytes);
        var path = ProofStorage.Location(ProofRoot, m, Convert.ToHexString(SHA256.HashData(bytes)) + extension);
        IslandStorage.CheckPath(Path.GetDirectoryName(path)!);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (D.Files.Any(f => Path.GetFileName(f.File) == Path.GetFileName(path))) { D.Status = "已跳过重复附件"; return; }

        if (!File.Exists(path))
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await output.WriteAsync(bytes);
        }
        else ProofStorage.Verify(path);
        string text = "";
        decimal amount = 0;
        try
        {
            (text, amount) = await Recognize(path, pdf);
            text = Regex.Replace(text, @"\s", "");
        } catch (Exception ex) { D.Status = "识别失败，请手填：" + ex.Message; }
        var number = a.PaymentProof ? "" : Regex.Match(text, @"发票号码[:：]?(\d{20}|\d{8})").Groups[1].Value;
        if (number != "" && D.Files.Any(f => f.Number == number)) { D.Status = "重复发票 " + number; return; }
        var foreign = Regex.Match(text, @"(?:USD|US\$|\$|EUR|€|GBP|£)(\d+(?:\.\d{1,2})?)");
        if (foreign.Success && !Regex.IsMatch(text, "人民币|CNY|￥|¥")) amount = 0;
        var note = a.PaymentProof ? (foreign.Success ? foreign.Value + " 请按付款时汇率折算" : "核对人民币扣款") : (text.Contains(Company) ? "已识别公司抬头" : "请人工验证抬头");
        D.Files.Add(new() { Kind = a.PaymentProof ? "付款凭证" : "发票", Description = a.Agent + (a.PaymentProof ? "付款" : "服务费"), Month = m, Agent = a.Agent, File = path, Number = number, Amount = amount, Foreign = decimal.TryParse(foreign.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var fx) ? fx : 0, Note = note });
        Save();
    }

    internal static async Task Replies()
    {
        using var c = new MailKit.Net.Imap.ImapClient();
        await c.ConnectAsync(D.ReplyHost, 993, true);
        await c.AuthenticateAsync(D.From, await Reveal(D.Password));
        await c.Inbox.OpenAsync(FolderAccess.ReadOnly);
        var entries = D.Sent.Where(x => x.Value > DateTime.Now.AddDays(-32)).OrderByDescending(x => x.Value).ToArray();
        if (entries.Length == 0) return;
        var ids = await c.Inbox.SearchAsync(SearchQuery.FromContains(To).And(SearchQuery.DeliveredAfter(entries.Last().Value.Date)));
        foreach (var id in ids.TakeLast(15))
        {
            var mail = await c.Inbox.GetMessageAsync(id);
            if (!mail.From.Mailboxes.Any(x => x.Address.Equals(To, StringComparison.OrdinalIgnoreCase)) || mail.Subject?.Contains("AIToken报销") != true) continue;
            var raw = mail.TextBody ?? Regex.Replace(mail.HtmlBody ?? "", "<[^>]+>", " ");
            var matches = entries.Where(x => mail.Date.LocalDateTime >= x.Value.AddSeconds(-1) && (entries.Length == 1 || raw.Contains(x.Key))).ToList();
            if (matches.Count == 1) D.Replies[matches[0].Key] = mail.Date.LocalDateTime.ToString("g") + "  " + raw[..Math.Min(raw.Length, 400)];
        }
    }
    static bool ValidHost(string host) => host.Contains('.') && Uri.CheckHostName(host) == UriHostNameType.Dns;
    static DateTime retryAfter;
    internal static bool ScanReady => D.Email != "" && ValidHost(D.Host) && D.Secret != "";
    static string[] SubjectAliases(string name) => name switch
    {
        "DeepSeek" => ["DeepSeek", "深度求索"],
        "WorkBuddy" => ["WorkBuddy", "Work Buddy"],
        "Claude Code" => ["Claude Code", "Claude", "Anthropic"],
        "Qwen" => ["Qwen", "通义千问"],
        "Kimi" => ["Kimi", "月之暗面"],
        "Codex" => ["Codex", "OpenAI"],
        _ => [name]
    };
    static string[] Terms(Claim a) => a.Keywords.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    static Claim[] MatchInvoice(Claim[] platforms, string subject, string[] senders)
    {
        var direct = platforms.Where(a => SubjectMatches(subject, a.Agent)).ToArray();
        if (direct.Length == 1) return direct;
        var candidates = direct.Length > 1 ? direct : platforms;
        bool invoice = Regex.IsMatch(subject, "发票|invoice", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return candidates.Where(a => Terms(a).Any(k => subject.Contains(k, StringComparison.OrdinalIgnoreCase)) ||
            (invoice && a.Sender.Length > 0 && senders.Contains(a.Sender, StringComparer.OrdinalIgnoreCase))).ToArray();
    }
    static bool SubjectMatches(string subject, string agent)
    {
        if (!Regex.IsMatch(subject, @"发票|invoice", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return false;
        return SubjectAliases(agent).Any(alias => Regex.IsMatch(subject, @"(?<![a-z0-9])" + Regex.Escape(alias) + @"(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }
    internal static async Task Scan(DateTime date)
    {
        if (!ScanReady) throw new Exception("请在设置 → AI 报销 → 邮箱与提醒中配置扫描发票的邮箱和授权码。");
        retryAfter = DateTime.Now.AddMinutes(15);
        int initialCount = D.Files.Count, matched = 0, attachmentCount = 0;
        D.Status = "正在扫描发票…";
        using var c = new MailKit.Net.Imap.ImapClient();
        await c.ConnectAsync(D.Host, 993, true);
        if (D.Host.EndsWith(".qiye.163.com", StringComparison.OrdinalIgnoreCase))
            await c.IdentifyAsync(new MailKit.Net.Imap.ImapImplementation { Name = "Island", Version = typeof(Reimbursement).Assembly.GetName().Version!.ToString(3) });
        await c.AuthenticateAsync(D.Email, await Reveal(D.Secret));
        await c.Inbox.OpenAsync(FolderAccess.ReadOnly);
        var start = new DateTime(date.Year, date.Month, 1);
        var platforms = D.Agents.Where(a => !a.PaymentProof && a.Skip != Key(date)).ToArray();
        var range = SearchQuery.DeliveredAfter(start).And(SearchQuery.DeliveredBefore(start.AddMonths(1).AddDays(3)));
        // Match decoded subjects locally. Some IMAP servers cannot search encoded Chinese subjects.
        var terms = platforms.SelectMany(Terms).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var ids = await c.Inbox.SearchAsync(range);
        int ambiguous = 0;
        foreach (var batch in ids.Chunk(100))
        {
            var summaries = await c.Inbox.FetchAsync(batch, MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope);
            foreach (var summary in summaries)
            {
                var subject = summary.Envelope?.Subject ?? "";
                if (!Regex.IsMatch(subject, "发票|invoice", RegexOptions.IgnoreCase) && !terms.Any(k => subject.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
                var matches = MatchInvoice(platforms, subject, summary.Envelope?.From.Mailboxes.Select(x => x.Address).ToArray() ?? []);
                if (matches.Length != 1) { ambiguous++; continue; }
                matched++; var a = matches[0];
                var mail = await c.Inbox.GetMessageAsync(summary.UniqueId);
                var parts = mail.BodyParts.OfType<MimePart>().Where(SupportedAttachment).ToList();
                attachmentCount += parts.Count;
                if (parts.Count == 0)
                    D.Status = a.Agent + " 邮件无支持的附件，金额候选 ¥" + ReadMoney(mail.TextBody ?? "") + "，请从原邮件下载";
                foreach (var part in parts)
                {
                    using var ms = new MemoryStream(); await part.Content!.DecodeToAsync(ms);
                    await Import(a, Key(date), ms.ToArray());
                }
            }
        }
        D.Last = DateTime.Now; retryAfter = default;
        D.Status = $"扫描完成 · 匹配 {matched} 封 · 附件 {attachmentCount} 个 · 新增 {D.Files.Count - initialCount} 张" + (matched > 0 && attachmentCount == 0 ? " · 请从原邮件下载发票" : "");
        if (ambiguous > 0) D.Status += $" · {ambiguous} 封发票邮件无法确定平台，已跳过";
        await c.DisconnectAsync(true); if (D.ReplyHost != "" && D.Sent.Count > 0) await Replies();
    }
    internal static decimal Adjusted(decimal amount, decimal sum, decimal desired) => Money((amount + desired - sum).ToString());
    internal static decimal Money(string s) => decimal.TryParse(s, out var n) && n > 0 && n == decimal.Round(n, 2) ? n : throw new Exception("请输入正数，最多两位小数");
    internal static (string Body, string[] Names) Describe(string m, List<Proof> files)
    {
        var body = FormattableString.Invariant($"报销月份：{m}\r\n合计金额：{files.Sum(f => f.Effective):F2}");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        foreach (var f in files)
        {
            var desc = f.Description.Trim();
            if (desc.Length == 0 || desc.Length > 60 || desc.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || desc.Contains('【') || desc.Contains('】'))
                throw new Exception("请填写 1–60 字的附件说明，不含文件名特殊字符或【】。");
            var prefix = f.Kind == "其他" ? "其他_" : FormattableString.Invariant($"{f.Kind}_{f.Amount:F2}_");
            string Name(string suffix) => prefix + "【" + desc + suffix + "】" + (f.Kind == "发票" ? ".pdf" : ".jpg");
            string name = Name("");
            for (int n = 2; !used.Add(name); n++) name = Name($"（{n}）");
            names.Add(name);
        }
        return (body, names.ToArray());
    }
    internal const string MailSubject = "AIToken报销";
    static async Task<MimeMessage> BuildMail(string recipient, string month, List<Proof> files)
    {
        var (body, names) = Describe(month, files);
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(D.From)); message.To.Add(MailboxAddress.Parse(recipient));
        message.Subject = MailSubject;
        var builder = new BodyBuilder { TextBody = body };
        for (int i = 0; i < files.Count; i++)
        {
            bool image = files[i].Kind != "发票";
            builder.Attachments.Add(names[i], await Attachment(files[i].File, image),
                image ? new MimeKit.ContentType("image", "jpeg") : new MimeKit.ContentType("application", "pdf"));
        }
        message.Body = builder.ToMessageBody();
        return message;
    }
}
