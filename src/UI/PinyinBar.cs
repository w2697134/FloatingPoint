using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class WinHelper {
    readonly Pinyin pinyin=new Pinyin();
    bool chinese=true,imeReady;
    StackPanel candidates;
    Border candidateCard;
    // A Canvas reports zero desired size. Preedit must never participate in
    // the DockPanel that measures the message viewport and the composer.
    void MountCandidates(){
        var overlay=new Canvas();
        candidates=new StackPanel();
        var viewport=new ScrollViewer{Content=candidates,Focusable=false,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
        candidateCard=new Border{Visibility=Visibility.Collapsed,Child=viewport,BorderBrush=rim,
            BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(11),Background=Brushes.Transparent,
            Padding=new Thickness(6,4,6,4)};
        Panel.SetZIndex(overlay,2);
        overlay.Children.Add(candidateCard);chatPages.Children.Add(overlay);
        overlay.SizeChanged+=delegate{PositionCandidates();};
        composer.SizeChanged+=delegate{PositionCandidates();};
        candidateCard.SizeChanged+=delegate{ClipUnderCandidates();};
    }
    void PositionCandidates(){
        if(candidateCard.Visibility!=Visibility.Visible)return;
        double bottom=composer.ActualHeight+5;
        candidateCard.Width=Math.Max(0,chatPages.ActualWidth);
        candidateCard.MaxHeight=Math.Max(0,chatPages.ActualHeight-bottom);
        Canvas.SetBottom(candidateCard,bottom);
        ClipUnderCandidates();
    }
    void ClipUnderCandidates(){
        if(candidateCard.Visibility!=Visibility.Visible){chatPageRoot.Clip=null;return;}
        double bottom=chatPages.ActualHeight-composer.ActualHeight-5;
        double top=bottom-candidateCard.ActualHeight;
        var region=new GeometryGroup();
        region.Children.Add(new RectangleGeometry(new Rect(0,0,chatPages.ActualWidth,Math.Max(0,top-2))));
        region.Children.Add(new RectangleGeometry(new Rect(0,Math.Max(0,bottom),chatPages.ActualWidth,composer.ActualHeight+5)));
        chatPageRoot.Clip=region;
    }
    void ShowCandidates(bool visible){
        if(candidateCard==null)return;
        candidateCard.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        if(visible){
            ((ScrollViewer)candidateCard.Child).ScrollToTop();
            PositionCandidates();
        }else chatPageRoot.Clip=null;
    }
    Border language;
    bool Composing {get{return pinyin.Preedit.Length>0;}}
    bool EnsurePinyin(){
        if(imeReady)return true;
        try{pinyin.Start(folder);imeReady=true;return true;}
        catch(Exception){
            pinyin.Dispose();chinese=false;UpdateLanguage();
            Notice("拼音未加载，已切换英文");return false;
        }
    }
    void UpdateLanguage(){
        if(language==null)return;
        ((TextBlock)language.Child).Text=chinese?"中":"英";
        language.ToolTip="切换中英文 · Shift / Ctrl + 空格";
    }
    Border LanguageButton(){
        language=Button("中",()=>{StartTyping();if(typing)ToggleLanguage();});
        language.Padding=new Thickness(0);language.Height=26;language.Width=26;
        language.Margin=new Thickness(0,5,5,0);
        language.VerticalAlignment=VerticalAlignment.Top;
        language.HorizontalAlignment=HorizontalAlignment.Right;
        UpdateLanguage();return language;
    }
    void ToggleLanguage(){
        if(Composing)FeedPinyin(0xff0d);
        chinese=!chinese;
        if(chinese)EnsurePinyin();
        UpdateLanguage();
    }
    void CancelPinyin(){
        if(Composing)pinyin.Clear();
        keys.Composing=false;
        if(candidates!=null){candidates.Children.Clear();ShowCandidates(false);}
    }
    bool FeedPinyin(int code){
        string result;
        bool handled=pinyin.Process(code,out result);
        if(result.Length>0)Put(result);
        DrawCandidates();
        return handled;
    }
    void DrawCandidates(){
        keys.Composing=Composing;
        if(candidates==null)return;
        candidates.Children.Clear();
        ShowCandidates(Composing);
        if(!Composing)return;
        var line=new DockPanel();
        if(!PrivateChat&&(pinyin.Page>0||!pinyin.Last)){
            foreach(int code in new[]{0xff56,0xff55}){
                bool next=code==0xff56;
                var page=Button(next?"›":"‹",()=>FeedPinyin(code));
                page.Width=25;page.Height=21;page.Padding=new Thickness(0);
                page.IsEnabled=next?!pinyin.Last:pinyin.Page>0;
                if(!page.IsEnabled)page.Opacity=.3;
                Add(line,page,Dock.Right);
            }
        }
        var spelling=Label(pinyin.Preedit,12);
        if(PrivateChat)spelling.Foreground=messageInk;
        spelling.TextTrimming=TextTrimming.CharacterEllipsis;spelling.TextWrapping=TextWrapping.NoWrap;
        spelling.Margin=new Thickness(5,1,0,1);
        line.Children.Add(spelling);candidates.Children.Add(line);
        var words=new WrapPanel();
        for(int i=0;i<pinyin.Choices.Length;i++){
            int key='1'+i;
            var b=Button((i+1)+" "+pinyin.Choices[i],()=>FeedPinyin(key),i==pinyin.Highlight);
            b.Padding=new Thickness(5,0,5,0);b.Height=25;
            b.MaxWidth=Math.Max(100,panel.Width-65);
            var text=(TextBlock)b.Child;text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
            if(PrivateChat)text.Foreground=messageInk;
            if(i==pinyin.Highlight)text.FontWeight=FontWeights.Bold;
            words.Children.Add(b);
        }
        candidates.Children.Add(words);
    }
    bool PinyinKey(int vk,int scan,bool shift,bool ctrl){
        if(ctrl&&vk==32){ToggleLanguage();return true;}
        if(!chinese)return false;
        if(Composing){
            if(vk==27){CancelPinyin();return true;}
            if(ctrl){CancelPinyin();return false;}
            int code=0;
            switch(vk){
                case 8:code=0xff08;break;
                case 13:code=0xff0d;break;
                case 32:code=32;break;
                case 33:case 189:code=0xff55;break;
                case 34:case 187:code=0xff56;break;
                case 37:code=0xff51;break;
                case 38:code=0xff52;break;
                case 39:code=0xff53;break;
                case 40:code=0xff54;break;
                case 46:code=0xffff;break;
            }
            if(vk>=97&&vk<=105)code=vk-96+'0';
            if(code!=0){FeedPinyin(code);return true;}
        }
        if(ctrl||capsOn||vk<32||vk>222)return false;
        string s=Translate(vk,scan,shift);
        if(s.Length!=1)return false;
        char ch=s[0];
        if(!Composing&&!(ch>='a'&&ch<='z')&&",.?!;:".IndexOf(ch)<0)return false;
        if(!EnsurePinyin())return false;
        bool was=Composing;
        return FeedPinyin(ch)||was;
    }
}
