using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

static partial class Connection {
    // The first provider and its preferred model define the startup selection.
    static List<Endpoint> groups=new List<Endpoint>();
    internal static IList<Endpoint> Groups {get{return groups.AsReadOnly();}}
    internal static Endpoint DefaultProvider {get{return groups.Count==0?null:groups[0];}}
    sealed class Profiles {
        public List<Endpoint> Saved {get;set;}
        public string RecentLocal {get;set;}
        public string RecentCloud {get;set;}
    }
    static string recentLocal,recentCloud;
    static string Ref(Endpoint e,string id){return "custom/"+e.ProviderId+"/"+id;}
    internal static Endpoint Recent(bool cloud,out string id){
        string wanted=cloud?recentCloud:recentLocal;
        Endpoint fallback=null;id=null;
        foreach(var e in groups){
            foreach(string candidate in e.Models){
                if(e.LocalModel(candidate)==cloud)continue;
                if(Ref(e,candidate)==wanted){id=candidate;return e;}
                if(fallback==null){fallback=e;id=candidate;}
            }
        }
        return fallback;
    }
    static string ValidRef(List<Endpoint> list,string value,bool cloud){
        if(!IsCustom(value))return null;
        var bits=value.Split(new[]{'/'},3);
        return bits.Length==3&&list.Any(e=>e.ProviderId==bits[1]&&e.Models.Contains(bits[2])&&e.LocalModel(bits[2])!=cloud)?value:null;
    }
    internal static void Remember(Endpoint profile,string id){
        if(!groups.Contains(profile)||!profile.Models.Contains(id))throw new InvalidOperationException();
        string value=Ref(profile,id);
        if(profile.LocalModel(id)){
            if(recentLocal==value)return;
            Persist(groups,value,recentCloud);
        }else{
            if(recentCloud==value)return;
            Persist(groups,recentLocal,value);
        }
    }
    static bool SameProvider(Endpoint a,Endpoint b){
        return a.CloudRelay==b.CloudRelay&&a.Protocol==b.Protocol&&a.BaseAddress()==b.BaseAddress()&&
            (a.Key??"")== (b.Key??"");
    }
    static void Normalize(Endpoint e){
        e.Address();
        e.Preferred=e.Model;
        e.Models=new[]{e.Model}.Concat(e.Models??new List<string>()).Where(m=>!String.IsNullOrWhiteSpace(m))
            .Select(m=>m.Trim()).Distinct(StringComparer.Ordinal).ToList();
    }
    static Endpoint LoadSaved(){
        string raw=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser));
        var profiles=json.Deserialize<Profiles>(raw);
        var saved=profiles.Saved??new List<Endpoint>();
        saved.Insert(0,json.Deserialize<Endpoint>(raw));
        var result=new List<Endpoint>();
        foreach(var e in saved){
            Normalize(e);
            if(String.IsNullOrEmpty(e.ProviderId))throw new InvalidDataException();
            var found=result.Find(x=>SameProvider(x,e));
            if(found==null)result.Add(e);
            else found.Models=found.Models.Concat(e.Models).Distinct(StringComparer.Ordinal).ToList();
        }
        groups=result;
        recentLocal=ValidRef(groups,profiles.RecentLocal,false);
        recentCloud=ValidRef(groups,profiles.RecentCloud,true);
        return result[0];
    }
    static Endpoint Snapshot(Endpoint e){
        return new Endpoint{RemoteModels=e.RemoteModels,CloudRelay=e.CloudRelay,ProviderId=e.ProviderId,Label=e.Label,Protocol=e.Protocol,Url=e.Url,Key=e.Key,Model=e.Preferred,Models=e.Models};
    }
    static void Persist(List<Endpoint> next){Persist(next,recentLocal,recentCloud);}
    static void Persist(List<Endpoint> next,string local,string cloud){
        local=ValidRef(next,local,false);cloud=ValidRef(next,cloud,true);
        if(next.Count==0)throw new ApplicationException("请先添加另一个供应商。");
        var root=Snapshot(next[0]);
        var raw=json.Serialize(new{RecentLocal=local,RecentCloud=cloud,root.RemoteModels,root.CloudRelay,root.ProviderId,root.Protocol,root.Url,root.Key,root.Model,root.Models,root.Label,
            Saved=next.Skip(1).Select(Snapshot).ToArray()});
        Directory.CreateDirectory(Endpoint.Root);
        if(unreadable&&File.Exists(FileName)){
            File.Copy(FileName,FileName+"."+Guid.NewGuid().ToString("N")+".bak");
            unreadable=false;
        }
        AtomicFile.Write(FileName,ProtectedData.Protect(Encoding.UTF8.GetBytes(raw),null,DataProtectionScope.CurrentUser));
        groups=next;recentLocal=local;recentCloud=cloud;
    }
    internal static void StoreProfile(Endpoint e,Endpoint original){
        Normalize(e);
        if(e.RemoteModels!=null)e.RemoteModels=e.RemoteModels.Where(e.Models.Contains).Distinct().ToList();
        var reclassified=original!=null&&e.Models.Any(id=>original.Models.Contains(id)&&original.LocalModel(id)!=e.LocalModel(id));
        e.ProviderId=original!=null&&!reclassified&&SameProvider(original,e)?original.ProviderId:Guid.NewGuid().ToString("N");
        var next=new List<Endpoint>(groups);
        int idx=original==null?-1:next.IndexOf(original);
        if(original!=null&&idx<0)throw new ApplicationException("连接已更改，请重新打开。");
        if(next.Any(x=>x!=original&&SameProvider(x,e)))throw new ApplicationException("这个连接已存在，请在原供应商内勾选模型。");
        if(idx<0)next.Add(e);else next[idx]=e;
        if(original==null&&e.LocalService&&recentLocal==null)Persist(next,Ref(e,e.Model),recentCloud);
        else if(original==null&&!e.LocalService&&recentCloud==null)Persist(next,recentLocal,Ref(e,e.Model));
        else Persist(next);
        if(Endpoint.Active==null||Endpoint.Active==original)Endpoint.Active=e;
    }
    internal static void Save(Endpoint e){
        if(!groups.Contains(e))throw new InvalidOperationException();
        Persist(new List<Endpoint>(groups));
    }
    internal static void SetDefault(Endpoint e,string model){
        if(!groups.Contains(e)||!e.Models.Contains(model))throw new InvalidOperationException();
        var next=new List<Endpoint>(groups);
        next.Remove(e);next.Insert(0,e);
        string last=e.Preferred;
        e.Preferred=model;
        try{Persist(next);}catch{e.Preferred=last;throw;}
    }
    internal static void Remove(Endpoint e){
        var next=new List<Endpoint>(groups);
        if(!next.Remove(e))throw new InvalidOperationException();
        if(next.Count==0){File.Delete(FileName);groups=next;recentLocal=recentCloud=null;Endpoint.Active=null;return;}
        Persist(next);
        if(Endpoint.Active==e)Activate(groups[0],groups[0].Preferred);
    }
    internal static void Activate(Endpoint e,string model){
        if(!groups.Contains(e)||!e.Models.Contains(model))throw new InvalidOperationException();
        var prior=e.Model;
        try{e.Model=model;e.Address();}
        catch{e.Model=prior;throw;}
        Endpoint.Active=e;
    }
}
