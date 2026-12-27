using System;
using System.Collections.Generic;

internal class ChatMessage {
    public string role;
    public string content;
}
internal sealed class ChatImageMessage : ChatMessage {
    public string[] images;
}

// Model-facing data contains only the user's text, selected images and completed replies.
internal sealed class DialogueBuffer {
    sealed class Turn {
        internal ChatMessage user,assistant;
        internal int cost;
    }
    readonly List<Turn> turns=new List<Turn>();
    internal int Count {get{return turns.Count;}}
    internal static int Estimate(string text,int pictures) {
        long units=0;
        foreach(char c in text??"")units+=c<128?1:4;
        return (int)Math.Min(2000000,12+units/3+pictures*1300);
    }
    internal static ChatMessage User(string text,List<string> images) {
        if(images==null||images.Count==0)return new ChatMessage{role="user",content=text??""};
        return new ChatImageMessage{role="user",content=text??"",images=images.ToArray()};
    }
    public void Clear(){turns.Clear();}
    public void Commit(string text,List<string> images,string answer,string verification=null) {
        if(String.IsNullOrWhiteSpace(answer))return;
        if(!String.IsNullOrEmpty(verification))answer+="\n\n[本地验证："+verification+"]";
        turns.Add(new Turn{user=User(text,images),assistant=new ChatMessage{role="assistant",content=answer},
            cost=Estimate(text,images==null?0:images.Count)+Estimate(answer,0)});
    }
    public void Restore(IEnumerable<WinHelper.Imported> rows) {
        Clear();
        var photos=new List<string>();string question=null;
        foreach(var row in rows) {
            if(row.error||row.incomplete){photos.Clear();question=null;continue;}
            if(row.mine){
                if(question!=null){question=null;photos.Clear();}
                if(row.image!=null)photos.Add(row.image);else question=row.text;
                continue;
            }
            if(question!=null||photos.Count>0)Commit(question,photos,row.text,row.verification);
            photos.Clear();question=null;
        }
    }
    public List<object> Select(int budget,out int omitted) {
        int start=turns.Count;
        while(start>0&&budget>=turns[start-1].cost)budget-=turns[--start].cost;
        omitted=start;
        var messages=new List<object>((turns.Count-start)*2+1);
        for(int i=start;i<turns.Count;i++){
            messages.Add(turns[i].user);
            messages.Add(turns[i].assistant);
        }
        return messages;
    }
}
