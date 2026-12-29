using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.Mathematics;
using WpfMath.Rendering;
using MD=Markdig.Extensions.Tables;
using Run=System.Windows.Documents.Run;
using Block=System.Windows.Documents.Block;
using Paragraph=System.Windows.Documents.Paragraph;
using Span=System.Windows.Documents.Span;

static class ChatLibraries {
    public static void Init(){
        AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e){
            string name=new AssemblyName(e.Name).Name;
            foreach(var a in AppDomain.CurrentDomain.GetAssemblies())if(a.GetName().Name==name)return a;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("lib."+name+".dll")){
                if(s==null)return null;
                using(var bin=new BinaryReader(s))return Assembly.Load(bin.ReadBytes((int)s.Length));
            }
        };
    }
}
partial class WinHelper {
    static class Syntax {
        internal static readonly MarkdownPipeline Pipeline=new MarkdownPipelineBuilder().UsePipeTables().UseMathematics().UseTaskLists().UseEmphasisExtras().Build();
        internal static readonly Regex Tokens=new Regex(@"(?<comment>//[^\n]*|#[^\n]*)|(?<literal>""[^""\n]*""|'[^'\n]*'|\b\d+(?:\.\d+)?\b)|(?<word>\b(?:for|if|in|while|class|return|def|import|from|as|public|private|static|void|var|let|const|new|async|await|else|function|true|false|null|True|False|None|try|catch|except|using|yield|break|continue)\b)",RegexOptions.Compiled);
    }
    static void Formula(InlineCollection dest,string tex,Brush ink){
        string code=tex.Trim();
        try{
            if(code.Length>1200||code.Length==0||Regex.IsMatch(code,@"\\(?:input|include|def|newcommand|renewcommand|rule|kern|hspace|vspace|fontsize|scalebox)\b"))throw new FormatException();
            int level=0;
            foreach(char c in code){if(c=='{'&&++level>32)throw new FormatException();if(c=='}')level--;}
            var f=WpfMath.Parsers.WpfTeXFormulaParser.Instance.Parse(code);
            var env=WpfTeXEnvironment.Create(XamlMath.TexStyle.Display,16,"Cambria Math",ink,Brushes.Transparent);
            var geometry=f.RenderToGeometry(env,16,0,0);
            if(geometry.Bounds.IsEmpty||geometry.Bounds.Width<1||geometry.Bounds.Height>350)throw new FormatException();
            var path=new System.Windows.Shapes.Path{Data=geometry,Fill=ink,Stretch=Stretch.Uniform,Width=Math.Min(geometry.Bounds.Width,230),Height=Math.Min(geometry.Bounds.Height,120),ToolTip=code};
            dest.Add(new InlineUIContainer(path){BaselineAlignment=BaselineAlignment.Center});
        }catch(Exception){dest.Add(new Run(code){FontFamily=new FontFamily("Cambria Math")});}
    }
    static void InlineText(InlineCollection dest,ContainerInline items,Brush ink){
        if(items==null)return;
        foreach(var x in items){
            var lit=x as LiteralInline;var emphasis=x as EmphasisInline;var code=x as CodeInline;
            var link=x as LinkInline;var math=x as MathInline;
            if(lit!=null)dest.Add(new Run(lit.Content.ToString()));
            else if(math!=null)Formula(dest,math.Content.ToString(),ink);
            else if(x is LineBreakInline)dest.Add(new LineBreak());
            else if(x is HtmlEntityInline)dest.Add(new Run(((HtmlEntityInline)x).Transcoded.ToString()));
            else if(x is HtmlInline)dest.Add(new Run(((HtmlInline)x).Tag));
            else if(x is Markdig.Extensions.TaskLists.TaskList)dest.Add(new Run(((Markdig.Extensions.TaskLists.TaskList)x).Checked?"☑ ":"☐ "));
            else if(code!=null)dest.Add(new Run(code.Content){FontFamily=new FontFamily("Consolas"),FontWeight=FontWeights.SemiBold});
            else if(x is ContainerInline){
                var span=new Span();
                if(emphasis!=null){
                    if(emphasis.DelimiterChar=='~')span.TextDecorations=TextDecorations.Strikethrough;
                    else if(emphasis.DelimiterCount>=2)span.FontWeight=FontWeights.Bold;
                    else span.FontStyle=FontStyles.Italic;
                }
                if(link!=null){span.TextDecorations=TextDecorations.Underline;span.ToolTip=link.Url;}
                InlineText(span.Inlines,(ContainerInline)x,ink);
                if(link!=null&&span.Inlines.Count==0)span.Inlines.Add(new Run(link.Url??""));
                dest.Add(span);
            }
        }
    }
    void AddBlocks(BlockCollection output,ContainerBlock source,Brush ink){
        foreach(var part in source){
            var p=new Paragraph{Margin=new Thickness(0,1,0,6),LineHeight=22};
            var code=part as CodeBlock;var heading=part as HeadingBlock;
            var leaf=part as LeafBlock;var list=part as ListBlock;
            if(part is MathBlock){p.TextAlignment=TextAlignment.Center;Formula(p.Inlines,code.Lines.ToString(),ink);}
            else if(code!=null){
                string raw=code.Lines.ToString().TrimEnd('\r','\n');
                var fenced=part as FencedCodeBlock;
                string language=fenced==null?"":fenced.Info??"";
                var head=new Paragraph{Margin=new Thickness(0,0,0,2),FontSize=11};
                head.Inlines.Add(new Run(language.Length==0?"代码":language));
                var copy=CopyAction(false,null,()=>Clipboard.SetText(raw),new StackPanel());
                head.Inlines.Add(new InlineUIContainer(copy){BaselineAlignment=BaselineAlignment.Center});output.Add(head);
                p.FontFamily=new FontFamily("Consolas");p.FontSize=13;p.LineHeight=18;
                p.BorderBrush=ColorOf("#60777777");p.BorderThickness=new Thickness(2,0,0,0);p.Padding=new Thickness(7,1,0,1);
                int i=0;
                if(raw.Length<24000)foreach(Match m in Syntax.Tokens.Matches(raw)){
                    if(m.Index>i)p.Inlines.Add(new Run(raw.Substring(i,m.Index-i)));
                    var r=new Run(m.Value);
                    if(m.Groups["word"].Success)r.FontWeight=FontWeights.Bold;
                    else if(m.Groups["comment"].Success){r.FontStyle=FontStyles.Italic;r.Foreground=ColorOf("#888888");}
                    else r.Foreground=ColorOf("#658971");
                    p.Inlines.Add(r);i=m.Index+m.Length;
                }
                if(i<raw.Length)p.Inlines.Add(new Run(raw.Substring(i)));
            }else if(list!=null){
                var items=new System.Windows.Documents.List{MarkerStyle=list.IsOrdered?TextMarkerStyle.Decimal:TextMarkerStyle.Disc,Margin=new Thickness(0,0,0,3),Padding=new Thickness(20,0,0,0)};
                int start;if(Int32.TryParse(list.OrderedStart,out start)&&start>0)items.StartIndex=start;
                foreach(var child in list){
                    var entry=new System.Windows.Documents.ListItem{Margin=new Thickness(0)};
                    AddBlocks(entry.Blocks,(ContainerBlock)child,ink);items.ListItems.Add(entry);
                }
                output.Add(items);continue;
            }else if(part is MD.Table){
                var table=new Table{CellSpacing=0,FontSize=12,Margin=new Thickness(0,3,0,8)};
                var rows=new TableRowGroup();table.RowGroups.Add(rows);
                foreach(MD.TableRow row in (MD.Table)part){
                    var tr=new TableRow();rows.Rows.Add(tr);if(row.IsHeader)tr.FontWeight=FontWeights.Bold;
                    foreach(MD.TableCell cell in row){
                        var tc=new TableCell{Padding=new Thickness(3,2,3,2),BorderThickness=new Thickness(0,0,0,1),BorderBrush=ColorOf("#45666666")};
                        AddBlocks(tc.Blocks,cell,ink);tr.Cells.Add(tc);
                    }
                }
                output.Add(table);continue;
            }else if(part is ThematicBreakBlock){p.BorderThickness=new Thickness(0,1,0,0);p.BorderBrush=ColorOf("#50666666");p.FontSize=1;p.LineHeight=2;}
            else if(leaf!=null){
                if(heading!=null){p.FontWeight=FontWeights.Bold;p.FontSize=heading.Level==1?18:heading.Level==2?16:15;p.LineHeight=p.FontSize+9;p.Margin=new Thickness(0,6,0,4);}
                if(leaf.Inline==null)p.Inlines.Add(new Run(leaf.Lines.ToString()));
                else InlineText(p.Inlines,leaf.Inline,ink);
            }else if(part is ContainerBlock){
                var section=new Section{Margin=new Thickness(0,2,0,5)};
                if(part is QuoteBlock){section.BorderThickness=new Thickness(2,0,0,0);section.BorderBrush=ColorOf("#77777777");section.Padding=new Thickness(8,0,0,0);}
                AddBlocks(section.Blocks,(ContainerBlock)part,ink);output.Add(section);continue;
            }
            output.Add(p);
        }
    }
}




partial class WinHelper {
    static string NormalizeMath(string input){
        // Keep fenced and inline code intact when converting LaTeX delimiters.
        return Regex.Replace(input,@"(?s)`{3}.*?`{3}|~~~.*?~~~|`[^`\n]*`|\\\[(.*?)\\\]|\\\((.*?)\\\)",m=>{
            if(m.Groups[1].Success)return "\n\n$$\n"+m.Groups[1].Value.Trim()+"\n$$\n\n";
            if(m.Groups[2].Success)return "$"+m.Groups[2].Value.Trim()+"$";
            return m.Value;
        },RegexOptions.None,TimeSpan.FromMilliseconds(180));
    }
    RichTextBox RichMessage(TextBox source){
        var doc=new FlowDocument{PagePadding=new Thickness(0),FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,
            TextAlignment=TextAlignment.Left,Background=Brushes.Transparent};
        doc.SetBinding(FlowDocument.FontWeightProperty,new System.Windows.Data.Binding("FontWeight"){Source=source});
        doc.SetBinding(FlowDocument.ForegroundProperty,new System.Windows.Data.Binding("Foreground"){Source=source});
        string md=NormalizeMath(source.Text);
        AddBlocks(doc.Blocks,Markdown.Parse(md,Syntax.Pipeline),source.Foreground);
        if(doc.Blocks.Count==0)doc.Blocks.Add(new Paragraph(new Run(source.Text)));
        var rich=new RichTextBox(doc){IsReadOnly=true,IsDocumentEnabled=true,Focusable=false,IsTabStop=false,ContextMenu=null,
            BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,IsInactiveSelectionHighlightEnabled=true,
            SelectionBrush=ColorOf("#888888"),SelectionOpacity=.42,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Cursor=Cursors.IBeam};
        TextPointer from=null;
        rich.PreviewMouseLeftButtonDown+=(o,e)=>{
            DependencyObject node=e.OriginalSource as DependencyObject;
            while(node!=null&&node!=rich){
                var control=node as Border;
                if(control!=null&&control.Cursor==Cursors.Hand)return;
                var content=node as FrameworkContentElement;
                node=content!=null?content.Parent:node is Visual?VisualTreeHelper.GetParent(node):null;
            }
            var at=rich.GetPositionFromPoint(e.GetPosition(rich),true);if(at==null)return;
            e.Handled=true;from=at;rich.Selection.Select(at,at);rich.CaptureMouse();
        };
        rich.PreviewMouseMove+=(o,e)=>{
            if(from==null||!rich.IsMouseCaptured)return;
            var at=rich.GetPositionFromPoint(e.GetPosition(rich),true);
            if(at!=null)rich.Selection.Select(from,at);
            double y=e.GetPosition(scroll).Y;
            if(y<6||y>scroll.ActualHeight-6)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+(y<6?-12:12));
        };
        rich.PreviewMouseLeftButtonUp+=(o,e)=>{
            if(from==null)return;from=null;rich.ReleaseMouseCapture();e.Handled=true;
            if(!rich.Selection.IsEmpty)try{Clipboard.SetText(rich.Selection.Text);}catch(ExternalException){Notice("复制失败");}
        };
        rich.PreviewMouseRightButtonUp+=(o,e)=>{
            e.Handled=true;try{Clipboard.SetText(rich.Selection.IsEmpty?source.Text:rich.Selection.Text);}catch(ExternalException){Notice("复制失败");}
        };
        return rich;
    }
    void FormatMessage(Border row,bool raw){
        var text=row.Tag as TextBox;if(text==null||!(text.Tag is bool))return;
        var bubble=(Border)((StackPanel)row.Child).Children[0];
        int i=messages.Children.IndexOf(row);
        var record=current!=null&&i>=0&&i<current.rows.Count?current.rows[i]:null;
        if(raw||text.Text.Length>100000){bubble.Child=text;return;}
        if(record!=null&&record.voices!=null&&record.voices.Length>0){
            bubble.Child=AttachmentView(record);return;
        }
        // Plain text stays in its original native control. Swap a single message atomically.
        if(!Regex.IsMatch(text.Text,@"[\\$*#~|_\x60<>]|\n|^\s*(?:- |\d+\. )")){bubble.Child=text;return;}
        try{bubble.Child=RichMessage(text);}
        catch(Exception ex){
            bubble.Child=text;
            new RunLog().Failure("消息排版",ex);
        }
    }
}
