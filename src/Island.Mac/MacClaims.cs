using Island.Mac;
using MailKit;
using Island.App.Persistence;
using System.Security.Cryptography;

namespace Island.App.Persistence
{
    internal static class IslandStorage
    {
        internal static string Claims(string root)=>Path.Combine(root,"Claims");
        internal static string Pending=>MacStorage.Pending;
        internal static bool Same(string a,string b)=>Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b),StringComparison.OrdinalIgnoreCase);
        internal static bool Inside(string path,string parent)=>Same(path,parent)||path.StartsWith(Path.TrimEndingDirectorySeparator(parent)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        internal static string Digest(string file){using var input=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(input));}
        internal static void CheckPath(string path)
        {
            for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
                if(dir.LinkTarget!=null)throw new IOException("不能使用符号链接目录");
        }
    }
}

namespace Island.App.UI
{
    internal sealed partial class Reimbursement
    {
        internal static KeychainValue Vault(string account)=>new("com.myjianglai.island.claims",account);
        static Task<string> Reveal(string account)=>Task.FromResult(Vault(account).Read<string>()??throw new IOException("未找到邮箱授权码"));
        static bool Decode(byte[] bytes)
        {
            using var source=new MemoryStream(bytes);
            using var image=new Avalonia.Media.Imaging.Bitmap(source);
            return true;
        }
        static async Task<(string Text, decimal Amount)> Recognize(string path,bool pdf)
        {
            var text = await MacServices.Run("/usr/bin/osascript","-l","JavaScript","-e",MediaScript,"--","ocr",path);
            return (text, ReadMoney(text));
        }
        static async Task<byte[]> Attachment(string path,bool payment)
        {
            ProofStorage.Verify(path);
            if(!payment && path.EndsWith(".pdf"))return await File.ReadAllBytesAsync(path);
            var tmp=Directory.CreateTempSubdirectory();
            var dest=Path.Combine(tmp.FullName,payment?"attachment.jpg":"attachment.pdf");
            try
            {
                await MacServices.Run("/usr/bin/osascript","-l","JavaScript","-e",MediaScript,"--",payment?"jpg":"pdf",path,dest);
                var bytes=await File.ReadAllBytesAsync(dest);
                if(Format(bytes)!=Path.GetExtension(dest))throw new IOException("附件转换失败");
                return bytes;
            }
            finally{File.Delete(dest);tmp.Delete();}
        }
        // Local Vision OCR, PDFKit page rendering and AppKit print preparation.
        const string MediaScript="""
ObjC.import('AppKit')
ObjC.import('PDFKit')
ObjC.import('Vision')
function run(args) {
    const url=$.NSURL.fileURLWithPath(args[1]), pages=[];
    let text='';
    if(args[1].endsWith('.pdf')) {
        const doc=$.PDFDocument.alloc.initWithURL(url);
        if(!doc.pageCount || doc.pageCount>30)throw Error('无法读取 PDF 或页数过多');
        for(let i=0;i<doc.pageCount;i++){
            const page=doc.pageAtIndex(i), box=page.boundsForBox(0).size;
            const scale=1600/Math.max(box.width,box.height);
            const str=ObjC.unwrap(page.string)||'';
            if(args[0]=='ocr' && /[0-9]+\.[0-9]{2}/.test(str))text+=str+'\n';
            else pages.push(page.thumbnailOfSizeForBox($.NSMakeSize(box.width*scale,box.height*scale),0));
        }
    } else pages.push($.NSImage.alloc.initWithContentsOfURL(url));
    if(args[0]=='ocr'){
        for(const img of pages){
            const request=$.VNRecognizeTextRequest.alloc.init;
            request.recognitionLanguages=$(['zh-Hans','en-US']);
            const handler=$.VNImageRequestHandler.alloc.initWithDataOptions(img.TIFFRepresentation,$.NSDictionary.dictionary);
            if(!handler.performRequestsError($([request]),null))throw Error('识别失败');
            for(let i=0;i<request.results.count;i++)text+=ObjC.unwrap(request.results.objectAtIndex(i).topCandidates(1).firstObject.string)+'\n';
        }
        return text;
    }
    if(args[0]=='pdf'){
        const doc=$.PDFDocument.alloc.init;
        doc.insertPageAtIndex($.PDFPage.alloc.initWithImage(pages[0]),0);
        if(!doc.writeToURL($.NSURL.fileURLWithPath(args[2])))throw Error('PDF 导出失败');
        return;
    }
    let width=1600,height=0;
    for(const p of pages)height+=width*p.size.height/p.size.width;
    const w=Math.max(width,height/1.5),h=Math.max(height,width/1.5),s=Math.min(1,5000/Math.max(w,h));
    const out=$.NSImage.alloc.initWithSize($.NSMakeSize(w*s,h*s));
    out.lockFocus();$.NSColor.whiteColor.set;$.NSRectFill($.NSMakeRect(0,0,w*s,h*s));
    let y=(h+height)/2;
    for(const p of pages){
        const ph=width*p.size.height/p.size.width;y-=ph;
        p.drawInRectFromRectOperationFraction($.NSMakeRect((w-width)*s/2,y*s,width*s,ph*s),$.NSZeroRect,2,1);
    }
    out.unlockFocus();
    const rep=$.NSBitmapImageRep.imageRepWithData(out.TIFFRepresentation);
    if(!rep.representationUsingTypeProperties(3,$.NSDictionary.dictionary).writeToFileAtomically(args[2],true))throw Error('JPG 导出失败');
}
""";
        internal static async Task Send(string month,List<Proof> files)
        {
            var now=DateTime.Today;
            if(month!=Key(now) && !(now.Day<=3 && month==Key(now.AddMonths(-1))))throw new IOException("不在报销期内");
            if(files.Any(f=>!f.Approved||f.TestOnly)||files.All(f=>f.Kind=="其他")||Missing(month)>0)throw new IOException("请补齐并确认所有凭证");
            if(!ValidHost(D.Smtp)||D.Password=="")throw new IOException("请先配置发送邮箱");
            var mail=await BuildMail(To,month,files);
            using var client=new MailKit.Net.Smtp.SmtpClient();
            await client.ConnectAsync(D.Smtp,465,true);
            await client.AuthenticateAsync(D.From,await Reveal(D.Password));
            await client.SendAsync(mail);
            D.Sent[month]=DateTime.Now;D.Replies.Remove(month);D.Status="已发送，等待财务回复";Save();
            await client.DisconnectAsync(true);
        }
        static DateTime nextScan;
        internal static async Task Tick(Action<string> alert,bool allowScan)
        {
            var now=DateTime.Now;
            if(busy||now<nextScan||damaged)return;
            nextScan=now.AddSeconds(30);
            var slot=now.Hour*60+now.Minute;
            int index=now.Day==3?2:0;
            var id=now.ToString("yyyyMMdd")+(slot>=D.Reminders[index+1]?"pm":"am");
            bool dueAlert=Reminder()!=""&&slot>=D.Reminders[index]&&D.Alert!=id;
            var due=now.Date.Add(D.Time);
            if(due>now)due=due.AddDays(-1);
            if(D.Mode==2 && (D.Day&127)>0)while((D.Day&(1<<(int)due.DayOfWeek))==0)due=due.AddDays(-1);
            if(allowScan&&ScanReady&&now>=retryAfter&&now.Day!=3&&(dueAlert||(D.Mode==0?now>=D.Last.AddHours(D.Hours):D.Last<due)))
            {
                busy=true;
                try{await Scan(DefaultMonth);Save();}
                catch(Exception ex){D.Status=ex.Message;}
                finally{busy=false;}
            }
            if(dueAlert&&Reminder()!=""){D.Alert=id;Save();alert(Reminder());}
        }
    }
}
