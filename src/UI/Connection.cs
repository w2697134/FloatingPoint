using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Threading;
using System.Collections.Generic;

static class Connection {
    sealed class Store {
        public string activeId {get;set;}
        public List<Endpoint> profiles {get;set;}
    }
    static string FileName {get{return Path.Combine(Endpoint.Root,"connection.bin");}}
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    public static List<Endpoint> Profiles=new List<Endpoint>();
    static void EnsureIds(List<Endpoint> list){
        foreach(var p in list){
            if(String.IsNullOrWhiteSpace(p.Id))p.Id=Guid.NewGuid().ToString("N");
        }
    }
    internal static void SaveAll(Endpoint active){
        if(String.IsNullOrWhiteSpace(active.Id))active.Id=Guid.NewGuid().ToString("N");
        int idx=Profiles.FindIndex(p=>p.Id==active.Id);
        if(idx>=0)Profiles[idx]=active;
        else Profiles.Add(active);
        Persist(active.Id);
        Endpoint.Active=active;
    }
    static void Persist(string activeId){
        Directory.CreateDirectory(Endpoint.Root);
        var payload=new Store{activeId=activeId,profiles=Profiles};
        byte[] encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(payload)),null,DataProtectionScope.CurrentUser);
        AtomicFile.Write(FileName,encrypted);
    }
    public static bool Select(string id){
        var target=Profiles.Find(p=>p.Id==id);
        if(target==null)return false;
        try{
            target.Address();
            Persist(target.Id);
            Endpoint.Active=target;
            return true;
        }catch{return false;}
    }
    internal static bool LoadSaved(){
        try{
            if(!File.Exists(FileName))return false;
            string raw=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser));
            var map=json.DeserializeObject(raw) as Dictionary<string,object>;
            if(map!=null&&map.ContainsKey("profiles")){
                var store=json.Deserialize<Store>(raw);
                if(store==null||store.profiles==null||store.profiles.Count==0)return false;
                var valid=new List<Endpoint>();
                foreach(var p in store.profiles){
                    if(p==null)continue;
                    try{p.Address();valid.Add(p);}catch{}
                }
                if(valid.Count==0)return false;
                EnsureIds(valid);
                Profiles=valid;
                var chosen=valid.Find(p=>p.Id==store.activeId)??valid[0];
                Endpoint.Active=chosen;
                return true;
            }
            var e=json.Deserialize<Endpoint>(raw);
            if(e==null)return false;
            e.Address();
            if(String.IsNullOrWhiteSpace(e.Id))e.Id=Guid.NewGuid().ToString("N");
            Profiles=new List<Endpoint>{e};
            Endpoint.Active=e;
            return true;
        }catch{return false;}
    }
    public static bool Start(){
        if(LoadSaved())return true;
        return Edit();
    }
    public static bool Edit(){
        using(var f=new Form{Text="浮点   /   模型连接",Font=new Font("Microsoft YaHei UI",10),BackColor=Color.White,
            StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=true}){
            bool hasPresets=Profiles.Count>0;
            int topShift=hasPresets?44:0;
            f.ClientSize=new Size(454,516+topShift);
            f.HandleCreated+=delegate{Privacy.Hide(f.Handle);};
            var old=Endpoint.Active;
            var title=new Label{Text="连接你的模型",Font=new Font(f.Font.FontFamily,17,FontStyle.Bold),AutoSize=true,Left=24,Top=20};
            f.Controls.Add(title);
            ComboBox presetBox=null;
            Button removePreset=null;
            string editingId=old!=null?old.Id:null;
            var proto=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
            proto.Items.AddRange(new[]{"OpenAI","Anthropic","Gemini","Ollama"});
            var url=new TextBox();var key=new TextBox{UseSystemPasswordChar=true};var model=new ComboBox{Name="model",DropDownStyle=ComboBoxStyle.DropDown};
            var fields=new Control[]{proto,url,key,model};
            var names=new[]{"接口协议","API URL","API Key","模型 ID"};
            for(int i=0;i<4;i++){
                f.Controls.Add(new Label{Text=names[i],AutoSize=true,Left=26,Top=70+topShift+i*64});
                fields[i].SetBounds(28,94+topShift+i*64,398,30);f.Controls.Add(fields[i]);
            }
            var scan=new Button{Text="检测",Left=350,Top=284+topShift,Width=76,Height=30,Visible=false};
            f.Controls.Add(scan);
            var tip=new Label{Left=125,Top=262+topShift,Width=302,Height=22,ForeColor=Color.DimGray,TextAlign=ContentAlignment.MiddleRight};
            f.Controls.Add(tip);
            int revision=0;
            bool loadingPreset=false;
            Action detect=async delegate{
                int ticket=++revision;
                scan.Enabled=false;tip.Text="检测中…";
                try{
                    using(var timeout=new CancellationTokenSource(4000)){
                        var ids=await Endpoint.DetectOllama(url.Text.Trim(),timeout.Token);
                        if(f.IsDisposed||ticket!=revision)return;
                        string previous=model.Text;
                        model.Items.Clear();model.Items.AddRange(ids);
                        model.Text=previous.Length==0&&ids.Length>0?ids[0]:previous;
                        tip.Text=ids.Length==0?"未找到模型，可手填":"本机 "+ids.Length+" 个模型";
                    }
                }catch(Exception ex){
                    if(!f.IsDisposed&&ticket==revision)tip.Text=ex is ApplicationException?ex.Message:"请启动 Ollama 或手填";
                }finally{if(!f.IsDisposed&&ticket==revision)scan.Enabled=true;}
            };
            scan.Click+=delegate{detect();};
            url.TextChanged+=delegate{if(loadingPreset)return;revision++;scan.Enabled=true;tip.Text="";model.Items.Clear();};
            proto.SelectedIndexChanged+=delegate{
                bool oll=proto.Text=="Ollama";
                model.Width=oll?314:398;scan.Visible=oll;
                if(loadingPreset)return;
                url.Text=new[]{"https://api.openai.com/v1","https://api.anthropic.com/v1","https://generativelanguage.googleapis.com/v1beta","http://127.0.0.1:11434/api"}[proto.SelectedIndex];
                key.Clear();model.Text="";model.Items.Clear();tip.Text="";
                if(oll&&f.Visible)detect();
            };
            var verify=new CheckBox{Text="允许在本机编译运行 AI 生成的代码（有风险）",AutoSize=true,Left=28,Top=328+topShift,Checked=old!=null&&old.TestCode};
            Action<Endpoint> fill=ep=>{
                loadingPreset=true;
                try{
                    if(ep==null){
                        editingId=null;
                        proto.SelectedItem="OpenAI";
                        url.Text="https://api.openai.com/v1";key.Clear();model.Text="";model.Items.Clear();verify.Checked=false;
                    }else{
                        editingId=ep.Id;
                        proto.SelectedItem=ep.Protocol;
                        url.Text=ep.Url??"";key.Text=ep.Key??"";model.Text=ep.Model??"";verify.Checked=ep.TestCode;
                    }
                    tip.Text="";
                }finally{loadingPreset=false;}
                if(proto.Text=="Ollama"&&f.Visible)detect();
            };
            if(hasPresets){
                presetBox=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Left=28,Top=64,Width=322,Height=30};
                removePreset=new Button{Text="删除",Left=358,Top=63,Width=68,Height=28};
                Action refillPresets=()=>{
                    presetBox.Items.Clear();
                    foreach(var p in Profiles)presetBox.Items.Add(p.DisplayName);
                    presetBox.Items.Add("+ 新建配置");
                    int sel=editingId==null?Profiles.Count:Profiles.FindIndex(p=>p.Id==editingId);
                    if(sel<0)sel=0;
                    presetBox.SelectedIndex=sel;
                    removePreset.Enabled=Profiles.Count>1&&sel<Profiles.Count;
                };
                presetBox.SelectedIndexChanged+=delegate{
                    int idx=presetBox.SelectedIndex;
                    if(idx<0)return;
                    removePreset.Enabled=Profiles.Count>1&&idx<Profiles.Count;
                    if(idx<Profiles.Count)fill(Profiles[idx]);
                    else fill(null);
                };
                removePreset.Click+=delegate{
                    int idx=presetBox.SelectedIndex;
                    if(idx<0||idx>=Profiles.Count||Profiles.Count<=1)return;
                    string removedId=Profiles[idx].Id;
                    Profiles.RemoveAt(idx);
                    if(Endpoint.Active!=null&&Endpoint.Active.Id==removedId)Endpoint.Active=Profiles[0];
                    Persist(Endpoint.Active.Id);
                    editingId=Profiles[0].Id;
                    refillPresets();
                    fill(Profiles[0]);
                };
                f.Controls.Add(presetBox);f.Controls.Add(removePreset);
                refillPresets();
            }
            if(old!=null)fill(old);
            else proto.SelectedItem="OpenAI";
            f.Shown+=delegate{if(proto.Text=="Ollama")detect();};
            var pack=new CheckBox{Text=SpeechPack.Installed?"离线转写已安装":"下载离线转写包  ·  1.63 GB（可选）",AutoSize=true,Left=28,Top=362+topShift,Enabled=!SpeechPack.Installed,Checked=SpeechPack.Installed};
            f.Controls.Add(pack);
            var info=new Label{Text="测试会发送一条简短请求，可能产生费用。",Left=25,Top=398+topShift,Width=404,Height=46,ForeColor=Color.DimGray};
            var go=new Button{Text="测试并保存",Left=28,Top=452+topShift,Width=398,Height=42,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(36,42,54),ForeColor=Color.White};
            f.Controls.AddRange(new Control[]{verify,info,go});
            var stop=new CancellationTokenSource();
            f.FormClosing+=delegate{stop.Cancel();};
            go.Click+=async delegate{
                var prior=editingId!=null?Profiles.Find(p=>p.Id==editingId):old;
                var e=new Endpoint{Id=editingId??Guid.NewGuid().ToString("N"),Protocol=proto.Text,Url=url.Text.Trim(),Key=key.Text.Trim(),Model=model.Text.Trim(),TestCode=verify.Checked};
                try{
                    if(prior!=null&&e.Key!=""&&prior.Key==e.Key&&prior.Address().Authority!=e.Address().Authority)
                        throw new ApplicationException("地址已更换，请更换密钥或先清空密钥。");
                    revision++;scan.Enabled=false;tip.Text="";
                    foreach(var c in fields)c.Enabled=false;
                    if(presetBox!=null)presetBox.Enabled=false;
                    if(removePreset!=null)removePreset.Enabled=false;
                    verify.Enabled=go.Enabled=false;info.Text="连接中…";
                    using(var cts=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
                        cts.CancelAfter(TimeSpan.FromSeconds(60));
                        await e.Send("Reply OK.",new List<object>{new ChatMessage{role="user",content="ping"}},16,"off",delegate{},cts.Token);
                    }
                    if(stop.IsCancellationRequested)return;
                    SaveAll(e);
                    if(pack.Checked&&!SpeechPack.Installed)SpeechDownload.Show(true);
                    f.DialogResult=DialogResult.OK;
                }catch(Exception ex){
                    if(stop.IsCancellationRequested)return;
                    info.Text=ex is ApplicationException?ex.Message:"连接或保存失败，请检查网络和配置。";
                    foreach(var c in fields)c.Enabled=true;
                    if(presetBox!=null)presetBox.Enabled=true;
                    if(removePreset!=null)removePreset.Enabled=Profiles.Count>1&&presetBox.SelectedIndex<Profiles.Count;
                    verify.Enabled=go.Enabled=scan.Enabled=true;
                }
            };
            f.AcceptButton=go;
            return f.ShowDialog()==DialogResult.OK;
        }
    }
}
