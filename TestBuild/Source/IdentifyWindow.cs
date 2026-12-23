using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;

namespace Singlight {
 internal sealed class IdentifyWindow:UI {
    readonly Recognition analysis;
    readonly ListBox options;
    readonly TextBox phrase;
    readonly Label message;
    readonly Button apply,find,web,local;
    readonly CancellationTokenSource cancel=new CancellationTokenSource();
    internal SongName ChoiceName;
    bool looking,closed;
    public IdentifyWindow(Recognition report){
        analysis=report;Text="Singlight Studio  |  Identify song";ClientSize=new Size(742,493);
        Lab("Identify song",24,12,400,42,24,paper,true);
        Lab(report.Searched?"Online + local":"Local analysis",535,17,180,32,15,mint,true).TextAlign=ContentAlignment.MiddleRight;
        Lab("Check the words detected from your take. Pick a distinctive line from the chorus.",25,60,694,26,15,grey);
        phrase=new TextBox{BackColor=field,ForeColor=paper,Font=Face(17),MaxLength=120,BorderStyle=BorderStyle.FixedSingle};
        phrase.SetBounds(26,96,688,35);Controls.Add(phrase);phrase.Text=Identify.Phrase(report.Words);
        find=Btn("Search Genius",26,143,164,38,Search);
        web=Btn("Search Google",200,143,160,38,()=>{
            string query=Uri.EscapeDataString("\""+phrase.Text.Trim()+"\" song lyrics");
            Process.Start(new ProcessStartInfo("https://www.google.com/search?q="+query){UseShellExecute=true});
        });
        local=Btn("All matches",545,143,169,38,()=>Display(analysis.Results,analysis.Note));
        Lab("These buttons share text only. Audio sharing is separate under Find melody.",26,188,695,32,14,grey);
        message=Lab("",26,222,692,42,15,mint,true);
        options=new ListBox{BackColor=card,ForeColor=paper,BorderStyle=BorderStyle.None,Font=Face(16),IntegralHeight=false,HorizontalScrollbar=true};
        options.SetBounds(26,270,689,135);Controls.Add(options);
        Btn("Keep current name",26,427,195,42,Close);
        apply=Btn("Use this name",509,427,205,42,Use,true);
        apply.DialogResult=DialogResult.None;
        phrase.TextChanged+=delegate{State();};
        options.SelectedIndexChanged+=delegate{State();};
        options.DoubleClick+=delegate{if(apply.Enabled)Use();};
        FormClosed+=delegate{closed=true;cancel.Cancel();cancel.Dispose();};
        Display(report.Results,report.Note);
    }
    void State(){
        if(closed)return;
        apply.Enabled=!looking&&options.SelectedItem!=null;apply.BackColor=apply.Enabled?mint:field;
        web.Enabled=find.Enabled=!looking&&phrase.Text.Trim().Length>=3;
        local.Enabled=!looking&&analysis.Results.Count>0;
    }
    void Display(List<MatchInfo> list,string msg){
        options.Items.Clear();foreach(var m in list)options.Items.Add(m);
        if(options.Items.Count>0)options.SelectedIndex=0;
        message.Text=msg;State();
    }
    void Use(){
        if(options.SelectedItem==null||looking)return;
        ChoiceName=((MatchInfo)options.SelectedItem).Name;DialogResult=DialogResult.OK;Close();
    }
    async void Search(){
        looking=true;State();message.Text="Searching for the words on Genius...";
        var token=cancel.Token;string q=phrase.Text.Trim();
        try{
            var found=await Task.Run(()=>Identify.Online(q,token));
            if(closed)return;
            Display(found,found.Count==0?"No suggestions. Try a different line or search Google.":"Genius suggestions. Check the artist and version before using a name.");
        }catch(Exception){if(!closed)message.Text="Genius is unavailable. Try Search Google or use a project match.";}
        finally{looking=false;State();}
    }
 }
}
