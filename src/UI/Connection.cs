using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Threading;
using System.Collections.Generic;
using System.Threading.Tasks;

static partial class Connection {
    static string FileName {get{return Path.Combine(Endpoint.Root,"connection.bin");}}
    static readonly JavaScriptSerializer json=new JavaScriptSerializer();
    internal static string Reference(bool local){
        using(var stream=typeof(Connection).Assembly.GetManifestResourceStream(local?"LOCAL.md":"CLOUD.md"))
        using(var reader=new StreamReader(stream,Encoding.UTF8))return reader.ReadToEnd().Replace("\r\n","\n").Replace("\n","\r\n");
    }
    static void ReferenceButtons(Form f,int x,int y,int width,int height){
        foreach(bool local in new[]{true,false}){
            string title=local?"复制本地参考":"复制云端参考";
            int w=(width-10)/2;
            var button=new Button{Name=local?"copyLocal":"copyCloud",Text=title,
                Left=x+(local?0:w+10),Top=y,Width=w,Height=height,FlatStyle=FlatStyle.Flat,
                BackColor=Color.FromArgb(242,244,247),ForeColor=Color.FromArgb(36,42,54),Font=new Font(f.Font,FontStyle.Bold)};
            button.FlatAppearance.BorderColor=Color.FromArgb(195,201,209);
            button.AccessibleDescription=title+"给 Agent，不含密钥";
            var reset=new System.Windows.Forms.Timer{Interval=2000};
            reset.Tick+=delegate{reset.Stop();button.Text=title;};
            button.Disposed+=delegate{reset.Dispose();};
            button.Click+=delegate{
                reset.Stop();
                try{Clipboard.SetText(Reference(local));button.Text=local?"本地已复制":"云端已复制";}
                catch(System.Runtime.InteropServices.ExternalException){button.Text="请重试";}
                reset.Start();
            };
            f.Controls.Add(button);
        }
    }
    static bool unreadable;
    internal static string LoadDefault(){
        unreadable=false;
        groups=new List<Endpoint>();Endpoint.Active=null;recentLocal=recentCloud=null;
        if(!File.Exists(FileName))return "";
        try{Endpoint.Active=LoadSaved();return ActiveId;}
        catch(Exception ex){unreadable=true;RunLog.Error("模型管理配置读取失败",ex);return "";}
    }
    internal static string ActiveId {get{return Endpoint.Active==null?"":"custom/"+Endpoint.Active.ProviderId+"/"+Endpoint.Active.Model;}}
    internal static bool IsCustom(string id){return id!=null&&id.StartsWith("custom/",StringComparison.Ordinal);}
    internal static string ModelName(string id){
        var parts=id.Split(new[]{'/'},3);
        return parts.Length==3?parts[2]:"未配置";
    }
    internal static bool RestoreModel(string id){
        var parts=id.Split(new[]{'/'},3);if(parts.Length!=3)return false;
        foreach(var p in groups)if(p.ProviderId==parts[1]&&p.Models.Contains(parts[2])){
            Activate(p,parts[2]);return true;
        }
        return false;
    }
    internal static async Task<Endpoint> Probe(string name,CancellationToken token){
        try{
            var e=new Endpoint{Protocol=name,Url=Endpoint.Defaults[name]};
            e.Models=new List<string>(await e.ListModels(token));
            return e;
        }
        catch{return null;}
    }
    static void CheckKey(Endpoint old,Endpoint e){
        if(old!=null&&!String.IsNullOrEmpty(e.Key)&&old.Key==e.Key&&
           old.BaseAddress().GetLeftPart(UriPartial.Authority)!=e.BaseAddress().GetLeftPart(UriPartial.Authority))
            throw new ApplicationException("切换服务请先更换密钥");
    }
    internal static async Task<bool> TestVision(Endpoint e,CancellationToken token){
        string digits=new Random().Next(100000,1000000).ToString();
        string data;
        using(var image=new Bitmap(640,200))
        using(var g=Graphics.FromImage(image))
        using(var font=new Font("Arial",112,FontStyle.Bold,GraphicsUnit.Pixel))
        using(var ms=new MemoryStream()){
            g.Clear(Color.White);
            g.DrawString(digits,font,Brushes.Black,82,32);
            image.Save(ms,ImageFormat.Png);
            ms.Position=0;data=new Picture(Picture.Read(ms)).Data;
        }
        var question=DialogueBuffer.User("Read the number in this image. Return only the digits.",new List<string>{data});
        var answer=await e.Send("Read the attached image.",new List<object>{question},16,"off",delegate{},token);
        return System.Text.RegularExpressions.Regex.IsMatch(answer,@"(?<!\d)"+digits+@"(?!\d)");
    }
    public static bool Edit(bool additional=false,Endpoint editing=null,bool? cloud=null){
        using(var f=new Form{Text="浮点   /   模型连接",Font=new Font("Microsoft YaHei UI",15,GraphicsUnit.Pixel),BackColor=Color.White,
            StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=true}){
            f.ClientSize=new Size(812,542);
            f.HandleCreated+=delegate{Privacy.Hide(f.Handle);};
            var old=additional?null:editing??Endpoint.Active;
            var title=new Label{Text=old!=null?"编辑供应商":cloud==true?"配置云端模型":cloud==false?"配置本地模型":"连接你的模型",Font=new Font(f.Font.FontFamily,23,FontStyle.Bold,GraphicsUnit.Pixel),AutoSize=true,Left=24,Top=20};
            f.Controls.Add(title);
            var proto=new ComboBox{Name="protocol",DropDownStyle=ComboBoxStyle.DropDownList};
            foreach(var name in Endpoint.Defaults.Keys)proto.Items.Add(name);
            var url=new TextBox();var key=new TextBox{UseSystemPasswordChar=true};var model=new ComboBox{Name="model",DropDownStyle=ComboBoxStyle.DropDown};
            var relay=new CheckBox{Name="relay",Text="本机代理转发至云端",AutoSize=true,Left=247,Top=69,Visible=false};
            f.Controls.Add(relay);
            var fields=new Control[]{proto,url,key,model,relay};
            var names=new[]{"服务商 / 协议","API URL","API Key","首选模型"};
            for(int i=0;i<4;i++){
                f.Controls.Add(new Label{Text=names[i],AutoSize=true,Left=26,Top=70+i*64});
                fields[i].SetBounds(28,94+i*64,398,30);f.Controls.Add(fields[i]);
            }
            var scan=new Button{Name="scan",Text="获取模型",Left=320,Top=284,Width=106,Height=32};
            model.Width=284;f.Controls.Add(scan);
            var tip=new Label{Left=111,Top=262,Width=316,Height=22,ForeColor=Color.DimGray,TextAlign=ContentAlignment.MiddleRight};
            f.Controls.Add(tip);
            var chooser=new ModelPicker(model);
            f.Controls.Add(chooser);
            f.AutoScroll=true;
            f.AutoScrollMinSize=new Size(802,528);
            var work=Screen.FromPoint(Cursor.Position).WorkingArea;
            f.Size=new Size(Math.Min(f.Width,work.Width-12),Math.Min(f.Height,work.Height-12));
            var details=new Label{Name="capabilities",Left=26,Top=318,Width=400,Height=22,ForeColor=Color.DimGray,AutoEllipsis=true};
            f.Controls.Add(details);
            int revision=0,inspectId=0;
            bool applying=false;
            List<string> remote=null;
            Action<Endpoint,string[]> fill=(service,ids)=>{
                remote=service.RemoteModels;
                if(service.Protocol=="Ollama"&&service.BaseAddress().IsLoopback&&!service.CloudRelay){
                    var ordered=new List<string>();
                    foreach(string name in ids)if(service.LocalModel(name))ordered.Add(name);
                    foreach(string name in ids)if(!service.LocalModel(name))ordered.Add(name);
                    ids=ordered.ToArray();
                }
                string previous=model.Text;
                model.Items.Clear();model.Items.AddRange(ids);
                model.Text=previous.Length==0&&ids.Length>0?ids[0]:previous;
                chooser.Fill(ids);
                tip.Text=ids.Length==0?"暂无模型，可手填":ids.Length+" 个模型";
            };
            Func<Endpoint> current=()=>new Endpoint{RemoteModels=remote,CloudRelay=relay.Checked,Protocol=proto.Text,Url=url.Text.Trim(),Key=key.Text.Trim(),Model=model.Text.Trim()};
            Action inspect=async delegate{
                int request=++inspectId;
                details.Text="";
                if(!model.Enabled||String.IsNullOrWhiteSpace(model.Text))return;
                var e=current();
                try{
                    if(!e.LocalService){
                        details.Text=e.BaseAddress().IsLoopback?"本机接口 · 转发至云端":"云端 · 以服务商实际支持为准";
                        return;
                    }
                    if(e.Protocol!="Ollama"&&e.Protocol!="LM Studio"){details.Text="本机接口 · 驻留由服务端管理";return;}
                    await Task.Delay(320);
                    if(request!=inspectId||f.IsDisposed||!model.Enabled)return;
                    if(!String.IsNullOrEmpty(e.Key)&&(old==null||e.Key!=old.Key||old.Url!=e.Url))return;
                    using(var cts=new CancellationTokenSource(3500)){
                        var capabilities=await e.DescribeLocal(cts.Token);
                        if(request==inspectId&&!f.IsDisposed)details.Text="本机 · "+(capabilities.Length>0?capabilities:"能力待测试");
                    }
                }catch{if(!f.IsDisposed&&request==inspectId)details.Text="能力待测试";}
            };
            model.TextChanged+=delegate{inspect();};
            Action<bool> detect=async first=>{
                int ticket=++revision;
                scan.Enabled=false;tip.Text="检测中…";
                try{
                    using(var timeout=new CancellationTokenSource(first?3500:30000)){
                        if(first){
                            var both=await Task.WhenAll(Probe("Ollama",timeout.Token),Probe("LM Studio",timeout.Token));
                            if(f.IsDisposed||ticket!=revision)return;
                            bool studio=(both[0]==null||both[0].Models.Count==0)&&
                                (both[1]!=null&&both[1].Models.Count>0||both[0]==null&&both[1]!=null||
                                both[0]==null&&both[1]==null&&!OllamaRuntime.Installed(false)&&OllamaRuntime.Installed(true));
                            if(model.Text.Length>0)return;
                            if(studio){applying=true;proto.SelectedItem="LM Studio";applying=false;}
                            var found=both[studio?1:0];
                            if(found!=null)fill(found,found.Models.ToArray());
                            tip.Text=found==null?(OllamaRuntime.Installed(studio)?"已安装 · 点获取模型启动":"未检测到服务，可手填"):
                                found.Models.Count==0?"已连接 · 暂无模型":proto.Text+" · "+found.Models.Count+" 个模型";
                            if(both[0]!=null&&both[1]!=null)tip.Text="Ollama "+both[0].Models.Count+" · LM Studio "+both[1].Models.Count;
                        }else{
                            var e=current();CheckKey(old,e);
                            if((e.Protocol=="Ollama"||e.Protocol=="LM Studio")&&!e.CloudRelay)await OllamaRuntime.Ensure(e.BaseAddress(),timeout.Token,e.Protocol=="LM Studio",null,e.Key);
                            var ids=await e.ListModels(timeout.Token);
                            if(!f.IsDisposed&&ticket==revision){fill(e,ids);inspect();}
                        }
                    }
                }catch(Exception ex){
                    if(!f.IsDisposed&&ticket==revision)tip.Text=ex is ApplicationException?ex.Message:"请检查服务或手填模型";
                }finally{if(!f.IsDisposed&&ticket==revision)scan.Enabled=true;}
            };
            scan.Click+=delegate{detect(false);};
            url.Leave+=delegate{
                Uri address;
                if(Uri.TryCreate(url.Text,UriKind.Absolute,out address)&&address.IsLoopback&&address.Port==11434&&proto.Text!="Ollama")
                    tip.Text="本机 Ollama 请选原生协议和 /api";
            };
            EventHandler changed=delegate{
                if(applying)return;
                revision++;inspectId++;remote=null;details.Text="";scan.Enabled=true;tip.Text="";model.Items.Clear();chooser.ClearDiscovered();
            };
            url.TextChanged+=delegate{
                Uri u;
                relay.Visible=Uri.TryCreate(url.Text,UriKind.Absolute,out u)&&u.IsLoopback;
                if(!relay.Visible)relay.Checked=false;
            };
            url.TextChanged+=changed;key.TextChanged+=changed;relay.CheckedChanged+=delegate{revision++;scan.Enabled=true;tip.Text="";inspect();};
            proto.SelectedIndexChanged+=delegate{
                if(!applying)revision++;
                relay.Checked=false;
                url.Text=Endpoint.Defaults[proto.Text];
                key.Clear();model.Text="";model.Items.Clear();chooser.Reset();tip.Text="";scan.Enabled=true;
                if(!applying&&f.Visible&&cloud!=true&&(proto.Text=="Ollama"||proto.Text=="LM Studio")){
                    var ticket=revision;
                    var service=proto.Text;
                    Action check=async delegate{
                        using(var cts=new CancellationTokenSource(3500)){
                            var found=await Probe(service,cts.Token);
                            if(ticket!=revision||f.IsDisposed||model.Text.Length>0)return;
                            if(found==null)tip.Text=OllamaRuntime.Installed(service=="LM Studio")?"已安装 · 点获取模型启动":"未检测到服务";
                            else fill(found,found.Models.ToArray());
                        }
                    };
                    check();
                }
            };
            proto.SelectedItem=old!=null?old.Protocol:cloud==true?"OpenAI":"Ollama";
            if(old!=null){url.Text=old.Url;relay.Checked=old.CloudRelay;key.Text=old.Key;remote=old.RemoteModels;model.Text=old.Preferred??old.Model;chooser.Restore(old);}
            f.Shown+=delegate{
                if(old==null){if(cloud!=true)detect(true);}
                else if(!old.CloudRelay&&(proto.Text=="Ollama"||proto.Text=="LM Studio")&&old.BaseAddress().IsLoopback)detect(false);
            };
            var info=new Label{Text="只测试首选模型。云端请求可能计费。",Left=25,Top=344,Width=404,Height=45,ForeColor=Color.DimGray};
            if(unreadable)info.Text="原配置无法读取，保存新配置前将保留加密备份。";
            var go=new Button{Text="测试并保存",Left=163,Top=395,Width=263,Height=42,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(36,42,54),ForeColor=Color.White};
            var vision=new Button{Text="测试识图",Left=28,Top=395,Width=125,Height=42};
            foreach(var b in new[]{scan,vision}){
                b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(194,199,206);
            }
            f.Controls.AddRange(new Control[]{info,vision,go});
            ReferenceButtons(f,28,452,398,44);
            f.Controls.Add(new Label{Text="可直接发给 Agent · 不含密钥",Left=28,Top=501,Width=398,Height=25,ForeColor=Color.DimGray,TextAlign=ContentAlignment.MiddleCenter});
            foreach(var c in fields)c.TextChanged+=delegate{info.Text=unreadable?"原配置无法读取，保存前将保留加密备份。":"只测试首选模型。云端请求可能计费。";};
            var stop=new CancellationTokenSource();
            f.FormClosing+=delegate{stop.Cancel();};
            EventHandler test=async (sender,args)=>{
                bool picture=sender==vision;
                var e=current();
                try{
                    CheckKey(old,e);
                    if(e.Protocol=="Ollama"&&e.BaseAddress().IsLoopback&&!e.LocalService&&!e.CloudRelay&&cloud==null&&
                        MessageBox.Show(f,"所选模型将通过 Ollama 向云端发送测试请求，继续吗？","确认云端请求",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    if(cloud.HasValue&&e.LocalService==cloud.Value)
                        throw new ApplicationException(cloud.Value?"请填写云端地址，或勾选本机代理转发。":"请使用本机地址并选择本地模型。");
                    revision++;scan.Enabled=false;tip.Text="";
                    foreach(var c in fields)c.Enabled=false;
                    chooser.Enabled=vision.Enabled=go.Enabled=false;info.Text=picture?"正在测试识图…":"连接中…";
                    using(var cts=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
                        cts.CancelAfter(TimeSpan.FromSeconds(60));
                        if(picture){
                            var ok=await TestVision(e,cts.Token);
                            if(!stop.IsCancellationRequested)info.Text=ok?"识图通过 · 正确读出随机数字":"未读对测试图，请检查模型是否支持图片，或重试。";
                            return;
                        }
                        await e.Send("Reply OK.",new List<object>{new{role="user",content="ping"}},16,"off",delegate{},cts.Token);
                    }
                    if(stop.IsCancellationRequested)return;
                    e.Models=chooser.Selected(e.Model);
                    e.Label=chooser.ProviderName;
                    StoreProfile(e,old);

                    f.DialogResult=DialogResult.OK;
                }catch(Exception ex){
                    if(stop.IsCancellationRequested)return;
                    info.Text=ex is ApplicationException?ex.Message:"连接或保存失败，请检查网络和配置。";
                }finally{
                    if(!stop.IsCancellationRequested){
                        foreach(var c in fields)c.Enabled=true;
                        chooser.Enabled=vision.Enabled=go.Enabled=scan.Enabled=true;
                    }
                }
            };
            go.Click+=test;vision.Click+=test;
            f.AcceptButton=go;
            return f.ShowDialog()==DialogResult.OK;
        }
    }
}
