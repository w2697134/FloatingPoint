using System;
using System.IO;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;

sealed class Picture
{
    public BitmapSource Preview;
    public string Data,Mime;
    private Picture(){}
    public static Picture FromEncoded(string base64){
        if(String.IsNullOrEmpty(base64))throw new InvalidDataException();
        var raw=Convert.FromBase64String(base64);
        using(var ms=new MemoryStream(raw)){
            return new Picture{
                Data=base64,
                Mime=base64.StartsWith("/9j/")?"image/jpeg":"image/png",
                Preview=Read(ms,420)
            };
        }
    }
    public Picture(BitmapSource source)
    {
        double scale=Math.Min(1,2048.0/Math.Max(source.PixelWidth,source.PixelHeight));
        if(scale<1)source=new TransformedBitmap(source,new ScaleTransform(scale,scale));
        var png=Encode(source,new PngBitmapEncoder());
        Mime="image/png";
        if(png.Length>1500000){
            var flat=new DrawingVisual();
            var r=new Rect(0,0,source.PixelWidth,source.PixelHeight);
            using(var dc=flat.RenderOpen()){dc.DrawRectangle(Brushes.White,null,r);dc.DrawImage(source,r);}
            var pixels=new RenderTargetBitmap(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Pbgra32);
            pixels.Render(flat);
            png=Encode(pixels,new JpegBitmapEncoder{QualityLevel=90});Mime="image/jpeg";
        }
        Data=Convert.ToBase64String(png);
        Preview=Read(new MemoryStream(png),420);
    }
    static byte[] Encode(BitmapSource src,BitmapEncoder encoder){
        using(var ms=new MemoryStream()){
            encoder.Frames.Add(BitmapFrame.Create(src));encoder.Save(ms);return ms.ToArray();
        }
    }
    public static BitmapSource Read(Stream s,int limit=2048)
    {
        var header=BitmapDecoder.Create(s,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
        int w=header.PixelWidth,h=header.PixelHeight;
        if(w<1||h<1||(long)w*h>120000000)throw new InvalidDataException();
        s.Position=0;
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
        image.StreamSource=s;
        if(Math.Max(w,h)>limit){if(w>=h)image.DecodePixelWidth=limit;else image.DecodePixelHeight=limit;}
        image.EndInit();image.Freeze();return image;
    }
}
partial class WinHelper
{
    readonly List<Picture> pics=new List<Picture>();
    WrapPanel tray;
    void EnablePictures(){
        foreach(var window in new[]{pet,panel}){
            window.AllowDrop=true;
            window.PreviewDragOver+=(o,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop)&&!e.Data.GetDataPresent(DataFormats.Bitmap)&&!e.Data.GetDataPresent("PNG"))return;
                e.Effects=DragDropEffects.Copy;e.Handled=true;
            };
            window.PreviewDrop+=(o,e)=>{try{if(Receive(e.Data))e.Handled=true;}catch(ExternalException){Notice("无法读取拖入的图片。");}};
        }
    }
    async void PasteHere(){
        for(int attempt=0;attempt<4;attempt++){
            try{
                var data=Clipboard.GetDataObject();
                if(Receive(data,true))return;
                if(data!=null&&data.GetDataPresent(DataFormats.UnicodeText)){
                    var text=data.GetData(DataFormats.UnicodeText) as string;
                    if(!String.IsNullOrEmpty(text)){
                        int left=box.MaxLength-box.Text.Length+Math.Abs(caret-anchor);
                        if(text.Length>left){Notice("文字超过输入框上限。");return;}
                        Put(text);return;
                    }
                }
                Notice("剪贴板里没有图片或文字。");return;
            }catch(ExternalException){}
            catch(Exception){break;}
            await System.Threading.Tasks.Task.Delay(60);
        }
        Notice("剪贴板暂时不可用，请再粘贴一次。");
    }
    void FilesPicked(string[] files){
        foreach(var path in files){
            try{
                using(var stream=File.OpenRead(path))Queue(Picture.Read(stream));
            }catch(Exception){Notice("图片无法读取，请试试 PNG 或 JPG。");}
        }
    }
    bool Receive(IDataObject data,bool pasting=false){
        if(data==null)return false;
        try{
            foreach(var format in new[]{"PNG","image/png","JFIF","image/jpeg"}){
                if(!data.GetDataPresent(format,false))continue;
                try{
                    var raw=data.GetData(format,false);
                    var stream=raw as Stream;
                    if(raw is byte[])stream=new MemoryStream((byte[])raw);
                    if(stream!=null){stream.Position=0;Queue(Picture.Read(stream));return true;}
                }catch(ExternalException){throw;}catch{}
            }
            if(data.GetDataPresent(DataFormats.FileDrop)){
                var paths=data.GetData(DataFormats.FileDrop) as string[];
                if(paths!=null&&paths.Length>0){FilesPicked(paths);return true;}
            }
            if(data.GetDataPresent(DataFormats.Bitmap)||data.GetDataPresent(DataFormats.Dib)||data.GetDataPresent("Format17")){
                var raw=data.GetData(DataFormats.Bitmap);
                var bits=raw as BitmapSource;
                if(bits!=null){Queue(new FormatConvertedBitmap(bits,PixelFormats.Bgr32,null,0));return true;}
                var bitmap=raw as System.Drawing.Bitmap;
                if(bitmap!=null){
                    using(var stream=new MemoryStream()){
                        bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);stream.Position=0;
                        Queue(Picture.Read(stream));return true;
                    }
                }
                if(pasting){
                    using(var image=System.Windows.Forms.Clipboard.GetImage()){
                        if(image!=null)using(var stream=new MemoryStream()){
                            image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);stream.Position=0;
                            Queue(Picture.Read(stream));return true;
                        }
                    }
                }
                throw new InvalidDataException();
            }
        }catch(ExternalException){throw;}catch(Exception){Notice("无法读取图片，请重新复制。");return true;}
        return false;
    }
    void Notice(string text){
        if(menu||!panel.IsVisible)Chat();
        ShowProgress(text);
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
        timer.Tick+=delegate{timer.Stop();if(activity==text)ShowProgress("");};timer.Start();
    }
    void Queue(BitmapSource img,bool keepPanel=false){
        var pic=new Picture(img);
        if(pic.Data.Length>5000000){if(!keepPanel)Notice("图片太大，请缩小后再试。");return;}
        pics.Add(pic);
        if(!keepPanel&&(menu||!panel.IsVisible))Chat();
        DrawTray(true);
    }
    void DrawTray(bool appended=false){
        if(tray==null)return;
        if(!appended||tray.Children.Count!=pics.Count-1)tray.Children.Clear();
        for(int i=tray.Children.Count;i<pics.Count;i++){
            var pic=pics[i];
            var tile=new Grid{Height=53,Width=53,Margin=new Thickness(0,0,2,5)};
            var preview=new Border{Width=43,Height=43,HorizontalAlignment=HorizontalAlignment.Left,
                VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new CornerRadius(8),
                Background=new ImageBrush(pic.Preview){Stretch=Stretch.UniformToFill}};
            var selected=pic;
            var remove=ImageAction("M 1,1 L 10,10 M 10,1 L 1,10","移除图片",()=>{
                if(pics.Remove(selected)){DrawTray();if(current!=null&&current.draftPics!=null)SaveDraft();}
            },24);
            remove.ToolTip="移除图片";
            remove.VerticalAlignment=VerticalAlignment.Top;remove.HorizontalAlignment=HorizontalAlignment.Right;
            tile.Children.Add(preview);tile.Children.Add(remove);tray.Children.Add(tile);
        }
        tray.Visibility=pics.Count>0?Visibility.Visible:Visibility.Collapsed;
        if(appended&&pics.Count>0){
            var latest=(FrameworkElement)tray.Children[tray.Children.Count-1];
            Dispatcher.BeginInvoke(new Action(()=>{
                if(latest.IsVisible&&latest.Parent==tray&&tray.Children.Count>0&&tray.Children[tray.Children.Count-1]==latest)
                    latest.BringIntoView();
            }),System.Windows.Threading.DispatcherPriority.Loaded);
        }
        Refresh();
    }
    void AddPhoto(Picture pic){
        if(webReady){if(!replaying)Refresh();return;}
        var view=new Image{Source=pic.Preview,MaxHeight=150,Stretch=Stretch.Uniform,StretchDirection=System.Windows.Controls.StretchDirection.DownOnly};
        var b=new Border{Child=view,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,3,7),
            Background=Brushes.Transparent,CornerRadius=new CornerRadius(9),Padding=new Thickness(4),Cursor=Cursors.Hand};
        b.MouseLeftButtonUp+=delegate{
            try{Clipboard.SetImage(Picture.Read(new MemoryStream(Convert.FromBase64String(pic.Data))));}catch(Exception){Notice("复制图片失败。");}
        };
        messages.Children.Add(MessageRow(b,true,null,()=>Clipboard.SetImage(Picture.Read(new MemoryStream(Convert.FromBase64String(pic.Data))))));if(replaying)return;
        Refresh();scroll.ScrollToEnd();
    }
}
