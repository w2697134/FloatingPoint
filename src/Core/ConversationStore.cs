using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Preserve the legacy JSON field names and the current user's Windows DPAPI scope.
internal sealed class ConversationStore {
    public sealed class Summary {
        public string id {get;set;}
        public string title {get;set;}
        public string model {get;set;}
        public string search {get;set;}
        public int windowK {get;set;}
        public bool hasDraft {get;set;}
        public DateTime time {get;set;}
        public long ticks {get;set;}
    }
    readonly string root;
    static readonly object indexGate=new object();
    public ConversationStore(string directory) { root=directory; }
    static JavaScriptSerializer Serializer() {
        return new JavaScriptSerializer {MaxJsonLength=Int32.MaxValue};
    }
    string IndexPath { get { return Path.Combine(root,"index.bin"); } }
    public string FileFor(string id) { return Path.Combine(root,Guid.Parse(id).ToString("D")+".bin"); }
    internal static Summary Summarize(WinHelper.Conversation c,long ticks){
        string name=String.IsNullOrWhiteSpace(c.title)?(String.IsNullOrWhiteSpace(c.draft)?"图片会话":c.draft):c.title;
        if(c.documentDraft!=null&&c.documentDraft.Length>0&&String.IsNullOrWhiteSpace(c.title)&&String.IsNullOrWhiteSpace(c.draft))name=c.documentDraft[0].name;
        bool hasDraft=c.draft!=null||c.draftPics!=null||c.documentDraft!=null||c.voiceDraft!=null;
        var sb=new StringBuilder();
        sb.AppendLine(name);
        if(!String.IsNullOrEmpty(c.draft))sb.AppendLine(c.draft);
        if(c.rows!=null)foreach(var m in c.rows){
            if(String.IsNullOrEmpty(m.text))continue;
            if(sb.Length>=4096)break;
            int take=Math.Min(4096-sb.Length,m.text.Length);
            sb.Append(m.text,0,take).Append('\n');
        }
        return new Summary{
            id=c.id,title=name,model=c.model,windowK=c.windowK,
            hasDraft=hasDraft,time=c.time,ticks=ticks,search=sb.ToString()
        };
    }
    Dictionary<string,Summary> ReadIndex(){
        var map=new Dictionary<string,Summary>(StringComparer.OrdinalIgnoreCase);
        try{
            if(!File.Exists(IndexPath))return map;
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(IndexPath),null,DataProtectionScope.CurrentUser);
            var list=Serializer().Deserialize<List<Summary>>(Encoding.UTF8.GetString(bytes));
            if(list!=null)foreach(var s in list)if(s!=null&&!String.IsNullOrEmpty(s.id))map[s.id]=s;
        }catch{}
        return map;
    }
    void WriteIndex(Dictionary<string,Summary> map){
        try{
            Directory.CreateDirectory(root);
            var list=new List<Summary>(map.Values);
            var payload=Encoding.UTF8.GetBytes(Serializer().Serialize(list));
            AtomicFile.Write(IndexPath,ProtectedData.Protect(payload,null,DataProtectionScope.CurrentUser));
        }catch{}
    }
    public void Save(WinHelper.Conversation state) {
        string path=FileFor(state.id);
        Directory.CreateDirectory(root);
        var payload=Encoding.UTF8.GetBytes(Serializer().Serialize(state));
        byte[] bytes=ProtectedData.Protect(payload,null,DataProtectionScope.CurrentUser);
        AtomicFile.Write(path,bytes);
        long ticks=File.GetLastWriteTimeUtc(path).Ticks;
        lock(indexGate){
            var map=ReadIndex();
            map[state.id]=Summarize(state,ticks);
            WriteIndex(map);
        }
    }
    public bool Delete(string id){
        string path=FileFor(id);
        try{if(File.Exists(path))File.Delete(path);}
        catch{return false;}
        lock(indexGate){
            var map=ReadIndex();
            if(map.Remove(id))WriteIndex(map);
        }
        return true;
    }
    public List<Summary> ListSummaries(out int failed){
        failed=0;
        var result=new List<Summary>();
        if(!Directory.Exists(root))return result;
        var files=new DirectoryInfo(root).GetFiles("*.bin");
        Array.Sort(files,(a,b)=>b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
        lock(indexGate){
            var map=ReadIndex();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed=false;
            foreach(var f in files){
                string stem=Path.GetFileNameWithoutExtension(f.Name);
                Guid key;
                if(!Guid.TryParse(stem,out key))continue;
                string id=key.ToString("D");
                seen.Add(id);
                long ticks=f.LastWriteTimeUtc.Ticks;
                Summary item;
                if(map.TryGetValue(id,out item)&&item.ticks==ticks){
                    result.Add(item);
                    continue;
                }
                try{
                    var c=Read(f.FullName);
                    item=Summarize(c,ticks);
                    map[id]=item;changed=true;
                    result.Add(item);
                }catch{failed++;}
            }
            var stale=new List<string>();
            foreach(var k in map.Keys)if(!seen.Contains(k))stale.Add(k);
            foreach(var k in stale){map.Remove(k);changed=true;}
            if(changed)WriteIndex(map);
        }
        result.Sort((a,b)=>b.time.CompareTo(a.time));
        return result;
    }
    public WinHelper.Conversation Read(string path) {
        string file=FileFor(Path.GetFileNameWithoutExtension(path));
        if(!String.Equals(Path.GetFullPath(path),Path.GetFullPath(file),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("会话路径无效");
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        var item=Serializer().Deserialize<WinHelper.Conversation>(Encoding.UTF8.GetString(bytes));
        if(item==null||item.rows==null||FileFor(item.id)!=file||item.rows.Exists(r=>r==null))
            throw new InvalidDataException("会话内容无效");
        // Older builds compared the display label to "完成". A verification
        // label was only written after the entire reply had arrived.
        foreach(var row in item.rows)
            if(!row.mine&&!row.error&&row.incomplete&&!String.IsNullOrEmpty(row.verification)&&!String.IsNullOrWhiteSpace(row.text))
                row.incomplete=false;
        return item;
    }
}

internal static class AtomicFile {
    public static void Write(string path,byte[] bytes) {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                output.Write(bytes,0,bytes.Length);
                output.Flush(true);
            }
            if(File.Exists(path)) File.Replace(temp,path,null);
            else File.Move(temp,path);
        } finally {
            try { if(File.Exists(temp)) File.Delete(temp); } catch(IOException) {}
        }
    }
    public static void WriteText(string path,string text) {
        Write(path,new UTF8Encoding(false).GetBytes(text));
    }
}
