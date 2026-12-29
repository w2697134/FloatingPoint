using System;
using System.Drawing;
using System.Windows.Forms;

static partial class Connection {
    static void StyleList(ListBox list){
        list.DrawMode=DrawMode.OwnerDrawFixed;list.ItemHeight=32;
        list.BackColor=Color.FromArgb(248,249,250);
        list.DrawItem+=delegate(object sender,DrawItemEventArgs args){
            if(args.Index<0||args.Index>=list.Items.Count)return;
            bool selected=(args.State&DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(selected?Color.FromArgb(222,225,229):list.BackColor))
                args.Graphics.FillRectangle(bg,args.Bounds);
            var area=Rectangle.Inflate(args.Bounds,-7,0);
            TextRenderer.DrawText(args.Graphics,list.Items[args.Index].ToString(),list.Font,area,
                Color.FromArgb(32,38,48),TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        };
    }
    internal static void Manage(){
        using(var f=new Form{Text="浮点   /   模型管理",Font=new Font("Microsoft YaHei UI",15,GraphicsUnit.Pixel),BackColor=Color.White,
            StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,TopMost=true}){
            f.ClientSize=new Size(680,443);f.AutoScroll=true;
            f.HandleCreated+=delegate{Privacy.Hide(f.Handle);};
            var title=new Label{Text="模型管理",Font=new Font(f.Font.FontFamily,23,FontStyle.Bold,GraphicsUnit.Pixel),AutoSize=true,Left=20,Top=16};
            ReferenceButtons(f,202,16,292,37);
            var add=new Button{Name="add",Text="＋ 添加供应商",Left=508,Top=16,Width=150,Height=37,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(36,42,54),ForeColor=Color.White};
            var left=new ListBox{Name="providers",Left=22,Top=96,Width=242,Height=274,BorderStyle=BorderStyle.FixedSingle,IntegralHeight=false,HorizontalScrollbar=true};
            var right=new ListBox{Name="models",Left=280,Top=96,Width=378,Height=274,BorderStyle=BorderStyle.FixedSingle,IntegralHeight=false,HorizontalScrollbar=true};
            StyleList(left);StyleList(right);
            var heading=new Label{Text="供应商",Top=68,Left=20,AutoSize=true};
            var summary=new Label{Top=68,Left=278,Height=25,Width=380,AutoEllipsis=true};
            var edit=new Button{Name="edit",Text="编辑",Left=22,Top=390,Width=88,Height=33};
            var remove=new Button{Name="remove",Text="删除",Left=119,Top=390,Width=88,Height=33};
            var prefer=new Button{Name="prefer",Text="设为默认模型",Left=516,Top=390,Width=142,Height=33};
            var status=new Label{Text="★ 启动默认",Left=277,Top=395,Height=25,Width=235,AutoEllipsis=true};
            foreach(var b in new[]{edit,remove,prefer}){
                b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(194,199,206);
            }
            f.Controls.AddRange(new Control[]{title,add,heading,summary,left,right,edit,remove,prefer,status});
            Func<Endpoint> selected=()=>left.SelectedIndex<0?null:groups[left.SelectedIndex];
            Action refresh=()=>{
                var p=selected();
                if(p==null)return;
                bool local=p.Models.Exists(m=>p.LocalModel(m)),remote=p.Models.Exists(m=>!p.LocalModel(m));
                summary.Text=(local&&remote?"本地 / 云端":local?"本地":"云端")+"  ·  "+p.Models.Count+" 个模型    "+new Uri(p.Url).Host;
                right.Items.Clear();
                foreach(string id in p.Models)right.Items.Add((p==DefaultProvider&&p.Preferred==id?"★  ":"     ")+id);
                right.SelectedIndex=p.Models.IndexOf(p.Preferred);
                remove.Enabled=groups.Count>0;
                status.Text="★ 启动默认";
            };
            Action<int> reload=i=>{
                left.Items.Clear();
                foreach(var p in groups)left.Items.Add((p==DefaultProvider?"★  ":"     ")+p.Caption);
                if(groups.Count>0)left.SelectedIndex=Math.Max(0,Math.Min(i,groups.Count-1));
                edit.Enabled=left.Items.Count>0;
                if(!edit.Enabled){remove.Enabled=prefer.Enabled=false;right.Items.Clear();status.Text="请添加供应商";summary.Text="已选模型";}
            };
            left.SelectedIndexChanged+=delegate{refresh();};
            right.SelectedIndexChanged+=delegate{
                var p=selected();
                prefer.Enabled=p!=null&&right.SelectedIndex>=0&&
                    (p!=DefaultProvider||p.Models[right.SelectedIndex]!=p.Preferred);
            };
            edit.Click+=delegate{int i=left.SelectedIndex;if(Edit(false,selected()))reload(i);};
            add.Click+=delegate{if(Edit(true))reload(groups.Count-1);};
            remove.Click+=delegate{
                var p=selected();
                if(p==null)return;
                if(MessageBox.Show(f,"删除此供应商及所选模型？聊天记录会保留。","浮点",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try{Remove(p);reload(0);}catch{status.Text="删除失败";}
            };
            prefer.Click+=delegate{
                var p=selected();if(p==null||right.SelectedIndex<0)return;
                try{SetDefault(p,p.Models[right.SelectedIndex]);reload(0);status.Text="已设为启动默认模型";}
                catch{status.Text="保存失败";}
            };
            reload(groups.IndexOf(Endpoint.Active));f.ShowDialog();
        }
    }
}
