using System;
using System.Linq;
using System.Collections.Generic;

namespace Singlight {
 // The pitch guide is sampled every 20 ms and includes three seconds of
 // video count-in. Real song time always starts at frame 150 of this guide.
 internal static class AutoSync {
    internal static bool Align(Project p){
        if(p==null||p.Pending||p.Lines.Count<4||p.LyricSource=="Editor"||
            p.Lines.Any(l=>l.Check=="Edited"||l.Check=="Restored"))return false;
        var guide=p.Guide();
        if(guide==null||guide.Length<200)return false;
        var starts=new List<int>();int silence=30;
        for(int i=150;i<guide.Length-5;i++){
            if(guide[i]==0){silence++;continue;}
            if(silence>=11){
                int count=0;
                for(int k=0;k<6;k++)if(guide[i+k]!=0)count++;
                if(count>=4)starts.Add(i-150);
            }
            silence=0;
        }
        if(starts.Count<4)return false;
        var beats=new List<int>();
        foreach(var line in p.Lines){
            int at=(int)Math.Round(line.A*50);
            if(beats.Count==0||at-beats.Last()>40)beats.Add(at);
        }
        var offsets=new List<int>();int j=0;
        foreach(int beat in beats){
            while(j<starts.Count&&starts[j]<beat-75)j++;
            for(int k=j;k<starts.Count&&starts[k]<=beat+75;k++)offsets.Add(starts[k]-beat);
        }
        if(offsets.Count<4)return false;
        // Select a unique, consistent offset. Reject ambiguous musical repeats
        // and small differences between a consonant and the first pitched note.
        var votes=new int[151];
        foreach(int d in offsets)for(int k=Math.Max(-75,d-5);k<=Math.Min(75,d+5);k++)
            votes[75+k]+=6-Math.Abs(d-k);
        int best=Array.IndexOf(votes,votes.Max())-75;
        if(Math.Abs(best)<8||votes[75+best]<votes[75]+12)return false;
        for(int i=0;i<votes.Length;i++)if(Math.Abs(i-75-best)>10&&votes[i]>.74*votes[75+best])return false;
        var group=offsets.Where(x=>Math.Abs(x-best)<=5).OrderBy(x=>x).ToArray();
        if(group.Length<Math.Max(4,beats.Count*.32))return false;
        int delta=group[group.Length/2]-2;
        if(Math.Abs(delta)<7)return false;
        try{
            var moved=Timing.Shift(p.Lines,delta*.02,p.Duration);
            p.Lines=moved;
            p.Report="Lyrics synced to the vocals. "+p.Report;return true;
        }catch(ArgumentException){return false;}
    }
 }
}
