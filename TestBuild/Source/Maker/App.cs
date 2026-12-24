using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Singlight {
 static class Player {
  static VoiceRoom.Device device;
  static double offset;
  public static void Stop(){if(device!=null){device.Dispose();device=null;}}
  public static double Position{get{return offset+(device==null?0:device.Seconds);}}
  public static string Status(string key){return device!=null&&!device.Ended?"playing":"stopped";}
  public static void Play(string path,double from=0,double end=0){
   Stop();
   if(!File.Exists(path))throw new IOException("The preview audio is missing.");
   bool clip=end>from;
   float[] samples=VoiceRoom.Audio.Decode(path,true,false,from,clip?(int)Math.Ceiling(end-from):0);
   if(clip&&samples.Length>(end-from)*96000)Array.Resize(ref samples,(int)((end-from)*48000)*2);
   if(samples.Length==0)throw new IOException("There is no audio at this time.");
   offset=from;device=VoiceRoom.Device.Playback(samples,2,0);
   try{device.Start();}catch{Stop();throw;}
  }
 }
 // Native trackbars normally page toward a press on the trough. Start a
 // continuous drag there too, committing a playback seek only on release.
 sealed class PreviewTrackBar:TrackBar {
  internal bool Tracking;
  internal Action BeginDrag,EndDrag;
  void Follow(IntPtr point){
   int x=unchecked((short)point.ToInt64());
   double part=Math.Max(0,Math.Min(1,(x-9.0)/Math.Max(1,ClientSize.Width-18)));
   Value=Minimum+(int)Math.Round((Maximum-Minimum)*part);
   OnScroll(EventArgs.Empty);
  }
  protected override void WndProc(ref Message m){
   const int Down=0x201,Move=0x200,Up=0x202,Double=0x203,Lost=0x215;
   if(m.Msg==Down||m.Msg==Double){
    Focus();Capture=true;Tracking=true;
    if(BeginDrag!=null)BeginDrag();Follow(m.LParam);return;
   }
   if(Tracking&&(m.Msg==Move||m.Msg==Up)){Follow(m.LParam);if(m.Msg==Move)return;}
   if(Tracking&&(m.Msg==Up||m.Msg==Lost)){
    Tracking=false;Capture=false;
    if(EndDrag!=null&&!Disposing&&!IsDisposed)EndDrag();
    if(m.Msg==Up)return;
   }
   base.WndProc(ref m);
  }
 }
 class SongPreview:UI {
  static int previewLevel=100;
  readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=35};
  public SongPreview(Project p,List<Line> lines,bool render){
   ClientSize=new Size(842,443);Text="Singlight Studio   /   Song preview";
   string path=File.Exists(p.Original)?p.Original:p.PathFor("Instrumental.mp3");
   bool guided=render&&p.Pending&&p.TimingPreview==lines;
   bool transcript=guided&&p.TranscriptPreview;
   bool partial=transcript&&p.PartialTranscript;
   Lab(partial?"Partial draft   /   Some lyrics may be missing":transcript?"Unverified words   /   Check the lyrics before rendering":guided?"Estimated timing   /   Check the song before rendering":p.Title,30,16,780,36,22,guided?VoiceColor(3):paper,true);
   var clock=Lab("",30,52,465,28,15,grey);
   var current=Lab("",34,90,774,128,30,mint,true);
   var next=Lab("",40,217,762,87,21,grey);
   current.TextAlign=next.TextAlign=ContentAlignment.MiddleCenter;
   var bar=new PreviewTrackBar{Minimum=0,Maximum=(int)Math.Ceiling(p.Duration*100),TickStyle=TickStyle.None,AutoSize=false};
   bar.SetBounds(26,316,790,36);Controls.Add(bar);
   float[] samples=null;VoiceRoom.Device output=null;
   Lab("Volume",509,52,65,28,15,grey);
   var volume=new PreviewTrackBar{Name="PreviewVolume",AccessibleName="Lyrics preview volume",Minimum=0,Maximum=100,
    TickStyle=TickStyle.None,AutoSize=false,SmallChange=1,LargeChange=5,Value=previewLevel,BackColor=ink};
   volume.SetBounds(574,55,179,28);Controls.Add(volume);
   var percent=Lab(previewLevel+"%",757,52,58,28,15,mint,true);
   volume.ValueChanged+=delegate{
    previewLevel=volume.Value;percent.Text=previewLevel+"%";
    if(output!=null)output.Volume=previewLevel/100f;
   };
   Action stop=()=>{if(output!=null){output.Dispose();output=null;}};
   Action<double> draw=t=>{
    int i=lines.FindIndex(l=>l.B>t);
    bool active=i>=0&&lines[i].A<=t;
    current.Text=active?lines[i].Text:i<0?"":Studio.Clock(lines[i].A-t);
    current.ForeColor=!active?grey:VoiceColor(lines[i].Singer);
    int j=i+(active?1:0);next.Text=j>=0&&j<lines.Count?lines[j].Text:"";
    clock.Text=Studio.Clock(t)+"   /   "+Studio.Clock(p.Duration)+"     "+(guided?"Back to edit the lyrics":p.Artist);
    bar.Value=Math.Min(bar.Maximum,(int)(100*t));
   };
   var toggle=Btn("Play",30,370,105,42,()=>{});
   Action start=()=>{
    stop();if(samples==null)return;
    if(bar.Value>=bar.Maximum-5)bar.Value=0;
    output=VoiceRoom.Device.Playback(samples,2,bar.Value*.01,volume.Value/100f);output.Start();toggle.Text="Pause";
   };
   toggle.Click+=delegate{if(output!=null){stop();toggle.Text="Play";}else try{start();}catch(Exception ex){Warn(ex.Message);}};
   bool resumeAfterDrag=false;
   bar.BeginDrag=()=>{resumeAfterDrag=output!=null;stop();};
   bar.EndDrag=()=>{if(resumeAfterDrag)try{start();}catch(Exception ex){Warn(ex.Message);}};
   bar.Scroll+=delegate{
    if(!bar.Tracking)bar.BeginDrag();
    int at=bar.Value;draw(at*.01);bar.Value=at;
    if(!bar.Tracking)bar.EndDrag();
   };
   var checks=lines.Where(l=>l.Check=="Review"||l.Check=="Gap").ToList();
   if(checks.Count>0){
    var jump=Btn("Next check ("+checks.Count+")",281,370,174,42,()=>{
     bool resume=output!=null;stop();
     var line=checks.FirstOrDefault(l=>l.A>bar.Value*.01+.04)??checks[0];
     draw(line.A);
     if(resume)start();
    });
    jump.Enabled=false;
    bar.EnabledChanged+=delegate{jump.Enabled=bar.Enabled;};
   }
   timer.Tick+=delegate{if(output==null)return;draw(output.Seconds);if(output.Ended){stop();toggle.Text="Replay";draw(0);}};
   Btn("Back",146,370,120,42,Close);
   if(render)Btn(partial?"Render with gaps":transcript?"Accept and render":p.Multiple?(p.ACappella&&p.Dual?"Render all three":"Render both videos"):"Render video",578,370,230,42,()=>{DialogResult=DialogResult.OK;Close();},true);
   toggle.Enabled=bar.Enabled=false;clock.Text="Preparing audio…";
   Shown+=async delegate{
    try{samples=await Task.Run(()=>VoiceRoom.Audio.Decode(path,true));if(IsDisposed||!Visible)return;
     toggle.Enabled=bar.Enabled=true;
     if(guided)draw(lines.Count==0?0:lines[0].A);else start();
     timer.Start();}
    catch(Exception ex){if(!IsDisposed)Warn(ex.Message);}
   };
   FormClosed+=delegate{timer.Dispose();stop();samples=null;};
  }
 }
  class UI : Form {
  static Color Tone(string role){return VoiceRoom.StudioColors.Drawing(role);}
  public static Color ink{get{return Tone("Canvas");}}
  public static Color card{get{return Tone("Panel");}}
  public static Color field{get{return Tone("Control");}}
  public static Color mint{get{return Tone("Accent");}}
  public static Color paper{get{return Tone("Text");}}
  public static Color grey{get{return Tone("Subtle");}}
  protected static Color VoiceColor(int singer){return Tone(singer==2?"Second":singer==3?"Coral":"Accent");}
  protected static Color Selection{get{return Tone("AccentWash");}}
  public static Font Face(float size,bool bold=false){return new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
  public UI(){
   Font=Face(14);BackColor=ink;ForeColor=paper;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
   Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
   HandleCreated+=delegate{VoiceRoom.Studio.ThemeCaption(Handle);};
  }
  protected Label Lab(string txt,int x,int y,int w,int h,float size,Color color,bool bold=false){
   var c=new Label{Text=txt,ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Font=Face(size,bold)};
   c.SetBounds(x,y,w,h);Controls.Add(c);return c;
  }
  protected Button Btn(string txt,int x,int y,int w,int h,Action a,bool main=false){
   var c=new Button{Text=txt,BackColor=main?mint:field,ForeColor=main?Tone("OnAccent"):paper,Font=Face(main?16:14,true),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseMnemonic=false,UseVisualStyleBackColor=false};
   c.FlatAppearance.BorderSize=0;c.FlatAppearance.MouseOverBackColor=main?Tone("Second"):Tone("SecondWash");
   c.SetBounds(x,y,w,h);c.Click+=(o,e)=>{try{a();}catch(Exception ex){Warn(ex.Message);}};Controls.Add(c);return c;
  }
  protected ComboBox Choice(int x,int y,int w,string[] opts){
   var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=field,ForeColor=paper,Font=Face(16),IntegralHeight=true};
   c.DrawMode=DrawMode.OwnerDrawFixed;c.ItemHeight=24;
   c.DrawItem+=(o,e)=>{if(e.Index<0)return;var use=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
    using(var b=new SolidBrush(use?Selection:field))e.Graphics.FillRectangle(b,e.Bounds);
    TextRenderer.DrawText(e.Graphics,c.Items[e.Index].ToString(),c.Font,new Rectangle(e.Bounds.X+5,e.Bounds.Y,e.Bounds.Width-6,e.Bounds.Height),c.Enabled?paper:grey,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);};
   c.Items.AddRange(opts);c.SelectedIndex=0;c.SetBounds(x,y,w,32);Controls.Add(c);return c;
  }
  protected void Warn(string t){MessageBox.Show(this,t,"Singlight",MessageBoxButtons.OK,MessageBoxIcon.Information);}
  protected string Choose(string filter){using(var d=new OpenFileDialog{Filter=filter,CheckFileExists=true,RestoreDirectory=true})return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;}
  protected void Box(Graphics g,int x,int y,int w,int h,Color color){using(var b=new SolidBrush(color))g.FillRectangle(b,x,y,w,h);}
 }
 class Editor:UI {
  DataGridView grid;Project p;TextBox title,artist;string source;bool changed;
  static TextBox Input(Form f,string s,int x,int y,int w){
   var tb=new TextBox{Text=s,Font=Face(17),BackColor=field,ForeColor=paper,BorderStyle=BorderStyle.FixedSingle,MaxLength=140};tb.SetBounds(x,y,w,32);f.Controls.Add(tb);return tb;
  }
  readonly Dictionary<DataGridViewRow,Line> timing=new Dictionary<DataGridViewRow,Line>();
  Label report;
  bool checking;
  static readonly string[] voices={"A","B","Both"};
  void Add(Line l){
   var row=grid.Rows[grid.Rows.Add(Studio.Clock(l.A),Studio.Clock(l.B),l.Text,voices[Math.Max(0,Math.Min(2,l.Singer-1))],l.Check??"")];
   row.Tag=l.Detected;timing[row]=l;
   if(!String.IsNullOrEmpty(l.Detected))row.Cells[2].ToolTipText="Detected: "+l.Detected+" (right-click for options)";
  }
  readonly Stack<Tuple<DataGridViewRow,int>> deletedLines=new Stack<Tuple<DataGridViewRow,int>>();
  void DeleteLine(DataGridViewRow row){
   if(row==null||row.DataGridView!=grid||grid.Rows.Count<=1||!grid.EndEdit())return;
   int index=row.Index;
   grid.Rows.Remove(row);
   deletedLines.Push(Tuple.Create(row,index));
  }
  void UndoLine(){
   if(deletedLines.Count==0||!grid.EndEdit())return;
   var item=deletedLines.Peek();
   int index=Math.Min(grid.Rows.Count,item.Item2);
   grid.Rows.Insert(index,item.Item1);
   deletedLines.Pop();grid.CurrentCell=item.Item1.Cells[2];grid.Focus();
  }
  bool filling;
  void Refill(List<Line> list){deletedLines.Clear();filling=true;try{timing.Clear();grid.Rows.Clear();foreach(var l in list)Add(l);}finally{filling=false;}}
  int Selected(){if(grid.CurrentCell==null)throw new Exception("Select a line first.");return grid.CurrentCell.RowIndex;}
  void Play(){
   grid.EndEdit();var row=grid.Rows[Selected()].Cells;
   Player.Play(source,Math.Max(0,Studio.Parse(Convert.ToString(row[0].Value))-.35),Studio.Parse(Convert.ToString(row[1].Value))+.2);
  }
  List<Line> ReadGrid(){
   var list=new List<Line>();grid.EndEdit();
   foreach(DataGridViewRow row in grid.Rows){
    if(row.IsNewRow)continue;
    try{list.Add(new Line(Studio.Parse(Convert.ToString(row.Cells[0].Value)),Studio.Parse(Convert.ToString(row.Cells[1].Value)),Convert.ToString(row.Cells[2].Value).Trim()){
     Singer=Math.Max(1,Array.IndexOf(voices,Convert.ToString(row.Cells[3].Value))+1),Check=Convert.ToString(row.Cells[4].Value),Detected=row.Tag as string});
     Line stored;if(timing.TryGetValue(row,out stored)&&stored.Text==list.Last().Text)list.Last().Marks=stored.Marks;
    }
    catch{throw new Exception("Check the start and end times in line "+(row.Index+1)+". Use mm:ss.xx.");}
   }
   if(string.IsNullOrWhiteSpace(title.Text))throw new Exception("Please add a song title.");
   var test=new Project{Lines=list,Duration=p.Duration};Studio.Check(test);
   return list;
  }
  List<Line> previous;
  string previousReport;
  Button undo;
  void Restore(){
   if(previous==null)return;
   Refill(previous);report.Text=previousReport;previous=null;undo.Enabled=false;
  }
  void Find(){
   var sheet=Lyrics.Profile(new Project{Artist=artist.Text,Title=title.Text,Duration=p.Duration,Hash=p.Hash});
   string url=sheet!=null?sheet.Url:"https://www.google.com/search?q="+Uri.EscapeDataString("\""+artist.Text+"\" \""+title.Text+"\" official lyrics");
   Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
  }
  async void Compare(bool pasted,bool replace=false,bool label=false){
   string before=report.Text;
   try{
    string words=pasted?Clipboard.GetText():null;
    if(pasted&&(String.IsNullOrWhiteSpace(words)||words.Length>100000))throw new Exception("Copy the complete lyrics first, one phrase per line with all repeated sections included.");
    var backup=grid.Rows.Count==0?new List<Line>():ReadGrid();
    var draft=new Project{Artist=artist.Text.Trim(),Title=title.Text.Trim(),Duration=p.Duration,Lines=grid.Rows.Count==0?new List<Line>():ReadGrid()};
    draft.Hash=p.Hash;draft.PitchGuide=p.PitchGuide;
    if(p.Draft!=null&&draft.Lines.Count==0)draft.Lines=p.Draft;
    checking=true;Enabled=false;report.Text=label?"Reading the lyrics in the label's video description...":pasted?"Aligning copied text...":"Checking artist, title, duration and words...";
    if(label){
     var sheet=Lyrics.Profile(draft);
     if(sheet==null)throw new Exception("The title, artist or duration changed. Check the details.");
     try{words=await Task.Run(()=>Lyrics.Publisher(sheet));}
     catch{throw new Exception("Could not read the label's description automatically. Click Open source, expand the description and copy all the lyrics. Then click Use copied lyrics.");}
    }
    string message=await Task.Run(()=>label?Lyrics.SelectSource(draft,new Project(),words,null,null,null):pasted?Lyrics.Compare(draft,words,"Copied lyrics",false,replace):Lyrics.Check(draft,CancellationToken.None));
    if(!pasted&&draft.LyricSource==null&&draft.TimingPreview!=null){
     previous=backup;previousReport=before;undo.Enabled=true;
     Refill(draft.TimingPreview);
     report.Text=(draft.TranscriptPreview?"Unverified detected words.":"Estimated studio timing.")+" Preview before saving or select Undo lookup to restore your edits.";
     changed=true;return;
    }
    if(!pasted&&draft.LyricSource==null){report.Text=message;return;}
    previous=backup;previousReport=before;undo.Enabled=true;
    Refill(draft.Lines);report.Text=message;changed=true;
   }catch(Exception ex){report.Text=before;Warn(ex.Message);}finally{checking=false;Enabled=true;}
  }
  void Save(){
   var list=ReadGrid();p.Report=reviewing?"Lyrics accepted in the editor. Preview the timing before rendering.":report.Text;
   p.TimingPreview=null;p.TranscriptPreview=p.PartialTranscript=false;p.Draft=null;p.VocalReview=false;p.VerificationIssue=null;p.LyricSource="Editor";p.Lines=list;p.Title=title.Text.Trim();p.Artist=artist.Text.Trim();p.Save();changed=false;DialogResult=DialogResult.OK;Close();
  }
  bool reviewing;
  internal static bool Reviewable(Line l){
   return l!=null&&!String.IsNullOrWhiteSpace(l.Text)&&!Lyrics.Filler(l.Text)&&l.A>=0&&l.B>l.A;
  }
  public Editor(Project project,bool reviewDraft=false){
   p=project;Text="Singlight Studio   /   Lyric editor";ClientSize=new Size(926,648);
   source=File.Exists(p.Original)?p.Original:p.PathFor("Instrumental.mp3");
   Lab("Title",26,12,360,24,14,grey,true);Lab("Artist",469,12,370,24,14,grey,true);
   title=Input(this,p.Title,26,39,424);artist=Input(this,p.Artist,469,39,430);
   report=Lab(p.Report??"Edit times and words. Choose A, B or Both for each line.",26,75,870,29,14,grey);
   grid=new DataGridView{BackgroundColor=card,BorderStyle=BorderStyle.None,GridColor=field,AutoGenerateColumns=false,RowHeadersVisible=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,EnableHeadersVisualStyles=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.CellSelect,ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableWithoutHeaderText,ColumnHeadersHeight=33,EditMode=DataGridViewEditMode.EditOnKeystrokeOrF2};
   grid.SetBounds(26,110,873,334);grid.RowTemplate.Height=32;
   grid.DefaultCellStyle=new DataGridViewCellStyle{BackColor=card,ForeColor=paper,SelectionBackColor=Selection,SelectionForeColor=paper,Font=Face(16),Padding=new Padding(5,0,0,0)};
   grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=field,ForeColor=mint,Font=Face(14,true),SelectionBackColor=field,Padding=new Padding(4)};
   grid.Columns.Add("a","Start");grid.Columns.Add("b","End");grid.Columns.Add("text","Lyrics");
   var parts=new DataGridViewComboBoxColumn{HeaderText="Voice",Width=90,FlatStyle=FlatStyle.Flat,DisplayStyle=DataGridViewComboBoxDisplayStyle.DropDownButton};
   parts.Items.AddRange(voices);grid.Columns.Add(parts);
   grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText="Check",Width=100,ReadOnly=true});
   grid.Columns[0].Width=100;grid.Columns[1].Width=100;grid.Columns[2].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
   grid.CellFormatting+=(o,e)=>{
    if(e.RowIndex<0)return;
    if(e.ColumnIndex==2||e.ColumnIndex==3){
     string voice=Convert.ToString(grid.Rows[e.RowIndex].Cells[3].Value);
     e.CellStyle.ForeColor=VoiceColor(voice=="Both"?3:voice=="B"?2:1);
    }
    if(e.ColumnIndex==4&&(Convert.ToString(e.Value)=="Review"||Convert.ToString(e.Value)=="Gap"))e.CellStyle.ForeColor=VoiceColor(3);
   };
   grid.CurrentCellDirtyStateChanged+=(o,e)=>{if(grid.IsCurrentCellDirty&&grid.CurrentCell.ColumnIndex==3)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
   var menu=new ContextMenuStrip{BackColor=card,ForeColor=paper,ShowImageMargin=false,Font=Face(14)};
   var remove=menu.Items.Add("Delete line");
   var restore=menu.Items.Add("Restore original");
   var undelete=menu.Items.Add("Undo delete");
   DataGridViewRow clicked=null;
   remove.Click+=delegate{DeleteLine(clicked);};
   restore.Click+=delegate{
    if(clicked==null||clicked.DataGridView!=grid||!(clicked.Tag is string))return;
    clicked.Cells[2].Value=clicked.Tag;clicked.Cells[4].Value="Restored";
   };
   undelete.Click+=delegate{UndoLine();};
   Disposed+=delegate{menu.Dispose();};
   grid.KeyDown+=(o,e)=>{
    if(e.KeyData==(Keys.Control|Keys.Z)&&!grid.IsCurrentCellInEditMode&&deletedLines.Count>0){
     UndoLine();e.SuppressKeyPress=true;
    }
   };
   grid.CellMouseClick+=(o,e)=>{
    if(e.Button!=MouseButtons.Right||e.RowIndex<0||e.ColumnIndex<0||!grid.EndEdit())return;
    clicked=grid.Rows[e.RowIndex];
    grid.CurrentCell=clicked.Cells[2];
    remove.Enabled=grid.Rows.Count>1;
    restore.Visible=clicked.Tag is string;
    undelete.Visible=deletedLines.Count>0;
    menu.Show(grid,grid.PointToClient(Cursor.Position));
   };
   foreach(DataGridViewColumn col in grid.Columns)col.SortMode=DataGridViewColumnSortMode.NotSortable;
   Controls.Add(grid);
   // Retain the speech anchors for alignment, but never prefill a new
   // failed lookup with guessed text. Keep manually edited drafts intact.
   bool anchorsOnly=p.VerificationIssue!=null&&p.Pending&&
       !p.Draft.Any(l=>l!=null&&(l.Check=="Edited"||l.Check=="Restored"));
   var reviewLines=anchorsOnly?new List<Line>():p.TimingPreview??p.Draft;
   reviewing=reviewDraft&&p.Pending&&reviewLines.Exists(Reviewable);
   if(reviewing){
    Refill(reviewLines.Where(Reviewable).Select(l=>new Line(l.A,l.B,l.Text){Singer=l.Singer,Marks=l.Marks,Check="Review"}).ToList());
   }else Refill(p.Lines);
   grid.CellValueChanged+=(o,e)=>{if(filling)return;changed=true;if(e.RowIndex<0)return;
    if(e.ColumnIndex==3)grid.InvalidateRow(e.RowIndex);
    if(e.ColumnIndex==2)grid.Rows[e.RowIndex].Cells[4].Value="Edited";
   };grid.RowsAdded+=(o,e)=>changed=true;grid.RowsRemoved+=(o,e)=>changed=true;
   title.TextChanged+=(o,e)=>changed=true;artist.TextChanged+=(o,e)=>changed=true;
   Lab("Voice A",26,446,88,30,14,VoiceColor(1),true);Lab("Voice B",114,446,90,30,14,VoiceColor(2),true);
   Lab("Both",207,446,120,30,14,VoiceColor(3),true);
   Btn("All A",312,446,74,30,()=>{
    grid.EndEdit();foreach(DataGridViewRow row in grid.Rows)row.Cells[3].Value="A";
   });
   Lab("Right-click a line to delete or restore it.",401,446,352,30,14,grey);
   undo=Btn("Undo lookup",759,446,140,31,Restore);undo.Enabled=false;
   Btn("Play line",26,486,102,36,Play);Btn("Stop",136,486,69,36,Player.Stop);
   Btn("+ Line",218,486,85,36,()=>{
    int i=grid.Rows.Count==0?0:Selected()+1;
    double t=i==0?0:Studio.Parse(Convert.ToString(grid.Rows[i-1].Cells[1].Value));
    double stop=i<grid.Rows.Count?Studio.Parse(Convert.ToString(grid.Rows[i].Cells[0].Value)):p.Duration;
    if(stop-t<.15&&i>0){t=(Studio.Parse(Convert.ToString(grid.Rows[i-1].Cells[0].Value))+stop)/2;grid.Rows[i-1].Cells[1].Value=Studio.Clock(t);}
    grid.Rows.Insert(i,Studio.Clock(t),Studio.Clock(Math.Min(t+3,stop)),"","A","");grid.CurrentCell=grid.Rows[i].Cells[2];grid.BeginEdit(true);
   });
   Btn("Remove",311,486,93,36,()=>DeleteLine(grid.CurrentRow));
   Btn("Import LRC",413,486,120,36,()=>{string f=Choose("Timed lyrics|*.lrc");if(f!=null)Refill(Studio.Import(f,p.Duration));});
   Lab("Shift all",567,486,70,36,14,grey);
   Action<double> shift=d=>{
    int selected=Selected();Refill(Timing.Shift(ReadGrid(),d,p.Duration));grid.CurrentCell=grid.Rows[selected].Cells[2];
   };
   Btn("− 0.1 s",633,486,89,36,()=>shift(-.1));Btn("+ 0.1 s",730,486,89,36,()=>shift(.1));
   bool hasSheet=Lyrics.Profile(p)!=null;
   Btn("Check online",26,541,117,42,()=>Compare(false));
   Btn(hasSheet?"Open source":"Find lyrics",150,541,118,42,Find);
   if(hasSheet)Btn("Load from label",275,541,131,42,()=>Compare(false,true,true));
   else Btn("Compare text",275,541,131,42,()=>Compare(true));
   Btn("Use copied lyrics",413,541,149,42,()=>Compare(true,true));
   Lab(hasSheet?"Load from label reads the YouTube description. Or copy its lyrics and choose Use copied lyrics. Check estimated times.":"Check online compares lyric sources. Compare text edits matching lines. Use copied lyrics replaces the full draft and estimates timing.",174,590,720,47,14,grey);
   if(p.Lines.Any(x=>x.Check=="Gap"))report.Text="Part of the vocal was unclear. Use copied lyrics to restore missing phrases or check the times manually.";
   if(hasSheet&&p.LyricSource==null&&p.Lines.All(x=>x.Check!="Synced")&&p.Lines.All(x=>x.Check!="Aligned"))report.Text="A timing guide is available. Choose Load from label to get the words, then review the estimated times.";
   Btn("Preview song",26,593,134,37,()=>{Player.Stop();using(var preview=new SongPreview(p,ReadGrid(),false))preview.ShowDialog(this);});
   if(anchorsOnly)report.Text=p.VerificationIssue;
   else if(reviewing)report.Text="Unverified words from your recording. Correct the lyrics and check the timing before saving.";
   Btn("Cancel",575,541,100,42,Close);Btn(reviewing?"Accept and save lyrics":"Save lyrics",685,541,214,42,Save,true);
   FormClosing+=(o,e)=>{if(checking)e.Cancel=true;};
   FormClosing+=(o,e)=>{Player.Stop();if(changed&&DialogResult!=DialogResult.OK)e.Cancel=MessageBox.Show(this,"Discard unsaved lyric changes?","Singlight",MessageBoxButtons.YesNo)!=DialogResult.Yes;};
  }
 }
}
