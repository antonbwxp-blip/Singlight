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
  [DllImport("winmm.dll",CharSet=CharSet.Unicode)] static extern int mciSendString(string command,StringBuilder value,int length,IntPtr callback);
  static int Cmd(string s){return mciSendString(s,null,0,IntPtr.Zero);}
  public static void Stop(){Cmd("close singlighttrack");}
  public static string Status(string key){var sb=new StringBuilder(64);mciSendString("status singlighttrack "+key,sb,64,IntPtr.Zero);return sb.ToString();}
  public static void Play(string path,double from=0,double end=0){
   Stop();if(!File.Exists(path)||Cmd("open "+Studio.Q(path)+" type mpegvideo alias singlighttrack")!=0){MessageBox.Show("Windows could not preview this MP3. You can still convert it.","Singlight");return;}
   Cmd("set singlighttrack time format milliseconds");
   string args=" from "+(int)(from*1000)+(end>from?" to "+(int)(end*1000):"");
   if(Cmd("play singlighttrack"+args)!=0)Cmd("play singlighttrack from "+(int)(from*1000));
  }
 }
 class UI : Form {
  public static Color ink=Color.FromArgb(14,17,27),card=Color.FromArgb(25,30,45),field=Color.FromArgb(38,45,64),mint=Color.FromArgb(100,243,208),paper=Color.FromArgb(245,248,255),grey=Color.FromArgb(172,182,205);
  public static Font Face(float size,bool bold=false){return new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
  public UI(){
   Font=Face(14);BackColor=ink;ForeColor=paper;AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
   Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  }
  protected Label Lab(string txt,int x,int y,int w,int h,float size,Color color,bool bold=false){
   var c=new Label{Text=txt,ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Font=Face(size,bold)};
   c.SetBounds(x,y,w,h);Controls.Add(c);return c;
  }
  protected Button Btn(string txt,int x,int y,int w,int h,Action a,bool main=false){
   var c=new Button{Text=txt,BackColor=main?mint:field,ForeColor=main?ink:paper,Font=Face(main?16:14,true),FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseMnemonic=false,UseVisualStyleBackColor=false};
   c.FlatAppearance.BorderSize=0;c.FlatAppearance.MouseOverBackColor=main?Color.FromArgb(142,255,225):Color.FromArgb(58,68,94);
   c.SetBounds(x,y,w,h);c.Click+=(o,e)=>{try{a();}catch(Exception ex){Warn(ex.Message);}};Controls.Add(c);return c;
  }
  protected ComboBox Choice(int x,int y,int w,string[] opts){
   var c=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,BackColor=field,ForeColor=paper,Font=Face(16),IntegralHeight=true};
   c.DrawMode=DrawMode.OwnerDrawFixed;c.ItemHeight=24;
   c.DrawItem+=(o,e)=>{if(e.Index<0)return;var use=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
    using(var b=new SolidBrush(use?Color.FromArgb(44,85,89):field))e.Graphics.FillRectangle(b,e.Bounds);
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
  void Add(Line l){grid.Rows.Add(Studio.Clock(l.A),Studio.Clock(l.B),l.Text);}
  void Refill(List<Line> list){grid.Rows.Clear();foreach(var l in list)Add(l);}
  int Selected(){if(grid.CurrentCell==null)throw new Exception("Select a line first.");return grid.CurrentCell.RowIndex;}
  void Play(){
   var row=grid.Rows[Selected()].Cells;
   Player.Play(source,Math.Max(0,Studio.Parse(Convert.ToString(row[0].Value))-.35),Studio.Parse(Convert.ToString(row[1].Value))+.2);
  }
  void Save(){
   var list=new List<Line>();grid.EndEdit();
   foreach(DataGridViewRow row in grid.Rows){
    if(row.IsNewRow)continue;
    try{list.Add(new Line(Studio.Parse(Convert.ToString(row.Cells[0].Value)),Studio.Parse(Convert.ToString(row.Cells[1].Value)),Convert.ToString(row.Cells[2].Value).Trim()));}
    catch{throw new Exception("Check the start and end times in line "+(row.Index+1)+". Use mm:ss.xx.");}
   }
   if(string.IsNullOrWhiteSpace(title.Text))throw new Exception("Please add a song title.");
   var test=new Project{Lines=list,Duration=p.Duration};Studio.Check(test);
   p.Lines=list;p.Title=title.Text.Trim();p.Artist=artist.Text.Trim();p.Save();changed=false;DialogResult=DialogResult.OK;Close();
  }
  public Editor(Project project){
   p=project;Text="Singlight   /   Lyric editor";ClientSize=new Size(926,630);
   source=File.Exists(p.Original)?p.Original:p.PathFor("Instrumental.mp3");
   Lab("Title",26,12,360,24,14,grey,true);Lab("Artist",469,12,370,24,14,grey,true);
   title=Input(this,p.Title,26,39,424);artist=Input(this,p.Artist,469,39,430);
   Lab("Times follow the MP3 in minutes and seconds. Double-click a cell to edit.",26,75,810,29,14,grey);
   grid=new DataGridView{BackgroundColor=card,BorderStyle=BorderStyle.None,GridColor=field,AutoGenerateColumns=false,RowHeadersVisible=false,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,EnableHeadersVisualStyles=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.CellSelect,ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableWithoutHeaderText,ColumnHeadersHeight=33,EditMode=DataGridViewEditMode.EditOnKeystrokeOrF2};
   grid.SetBounds(26,110,873,364);grid.RowTemplate.Height=32;
   grid.DefaultCellStyle=new DataGridViewCellStyle{BackColor=card,ForeColor=paper,SelectionBackColor=Color.FromArgb(41,94,96),SelectionForeColor=paper,Font=Face(16),Padding=new Padding(5,0,0,0)};
   grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=field,ForeColor=mint,Font=Face(14,true),SelectionBackColor=field,Padding=new Padding(4)};
   grid.Columns.Add("a","Start");grid.Columns.Add("b","End");grid.Columns.Add("text","Lyrics");
   grid.Columns[0].Width=113;grid.Columns[1].Width=113;grid.Columns[2].AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill;
   foreach(DataGridViewColumn col in grid.Columns)col.SortMode=DataGridViewColumnSortMode.NotSortable;
   Controls.Add(grid);Refill(p.Lines);
   grid.CellValueChanged+=(o,e)=>changed=true;grid.RowsAdded+=(o,e)=>changed=true;grid.RowsRemoved+=(o,e)=>changed=true;
   title.TextChanged+=(o,e)=>changed=true;artist.TextChanged+=(o,e)=>changed=true;
   Btn("Play line",26,486,102,36,Play);Btn("Stop",136,486,69,36,Player.Stop);
   Btn("+ Line",218,486,85,36,()=>{
    int i=grid.Rows.Count==0?0:Selected()+1;
    double t=i==0?0:Studio.Parse(Convert.ToString(grid.Rows[i-1].Cells[1].Value));
    double stop=i<grid.Rows.Count?Studio.Parse(Convert.ToString(grid.Rows[i].Cells[0].Value)):p.Duration;
    if(stop-t<.15&&i>0){t=(Studio.Parse(Convert.ToString(grid.Rows[i-1].Cells[0].Value))+stop)/2;grid.Rows[i-1].Cells[1].Value=Studio.Clock(t);}
    grid.Rows.Insert(i,Studio.Clock(t),Studio.Clock(Math.Min(t+3,stop)),"");grid.CurrentCell=grid.Rows[i].Cells[2];grid.BeginEdit(true);
   });
   Btn("Remove",311,486,93,36,()=>grid.Rows.RemoveAt(Selected()));
   Btn("Import LRC",413,486,120,36,()=>{string f=Choose("Timed lyrics|*.lrc");if(f!=null)Refill(Studio.Import(f,p.Duration));});
   Lab("Shift all",567,486,70,36,14,grey);
   Action<double> shift=d=>{
    foreach(DataGridViewRow row in grid.Rows)for(int i=0;i<2;i++)row.Cells[i].Value=Studio.Clock(Math.Max(0,Math.Min(p.Duration,Studio.Parse(Convert.ToString(row.Cells[i].Value))+d)));
   };
   Btn("− 0.1 s",633,486,89,36,()=>shift(-.1));Btn("+ 0.1 s",730,486,89,36,()=>shift(.1));
   Lab((source==p.Original?"Previewing the original recording":"Previewing the backing track")+"   ·   "+Studio.Clock(p.Duration),26,552,480,36,14,grey);
   Btn("Cancel",575,549,100,46,Close);Btn("Save lyrics",685,549,214,46,Save,true);
   FormClosing+=(o,e)=>{Player.Stop();if(changed&&DialogResult!=DialogResult.OK)e.Cancel=MessageBox.Show(this,"Discard unsaved lyric changes?","Singlight",MessageBoxButtons.YesNo)!=DialogResult.Yes;};
  }
 }
 class MainWindow:UI {
  Label track,info,output,status,sub,percent,lyricLabel;Button choose,preview,folder,go,edit,play,open,load,import,reset;
  ComboBox language,quality,theme,format;CheckBox pause;
  string path,destination,lrc;Project project;CancellationTokenSource task;int progress;bool playing,stale;Image art;bool stopping;
  string[] codes={"en","auto","he","es","fr","de","it","pt","ru","ar","ja","ko","zh","hi","uk","nl","pl","tr"};
  public MainWindow(){
   Text="Singlight   •   Karaoke Studio";ClientSize=new Size(938,640);AllowDrop=true;
   destination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"Singlight");
   Lab("Singlight",80,18,220,44,28,paper,true);
   Lab("KARAOKE  STUDIO",82,57,235,23,12,grey,true);
   load=Btn("Open project",748,28,156,41,OpenProject);
   Lab("01    RECORDING",51,118,282,25,14,mint,true);
   choose=Btn("Choose MP3",52,329,160,41,()=>Pick(Choose("MP3 recordings|*.mp3")));
   preview=Btn("Preview",224,329,117,41,Toggle);
   track=Lab("Drop an MP3 here",52,236,288,40,20,paper,true);
   info=Lab("Your recording stays on this PC.",52,276,289,35,14,grey);
   Lab("02    VIDEO SETTINGS",410,118,325,25,14,mint,true);
   Lab("Singing language",410,151,230,24,14,grey);Lab("Vocal removal",657,151,232,24,14,grey);
   language=Choice(410,179,224,new[]{"English","Detect language","Hebrew","Spanish","French","German","Italian","Portuguese","Russian","Arabic","Japanese","Korean","Chinese","Hindi","Ukrainian","Dutch","Polish","Turkish"});
   quality=Choice(657,179,224,new[]{"Standard","Enhanced · slower"});
   Lab("Video quality",410,216,225,23,14,grey);Lab("Highlight color",657,216,225,23,14,grey);
   format=Choice(410,243,224,new[]{"1080p  ·  Full HD","720p  ·  HD"});
   theme=Choice(657,243,224,new[]{"Aurora  ·  Mint","Amber  ·  Gold","Orchid  ·  Pink"});
   theme.SelectedIndexChanged+=(o,e)=>Invalidate();
   lyricLabel=Lab("Automatic transcription",410,285,294,32,15,paper,true);
   import=Btn("Use LRC",743,285,138,34,Import);
   pause=new CheckBox{Text="Review lyrics before rendering",BackColor=Color.Transparent,ForeColor=grey,FlatStyle=FlatStyle.Flat,Font=Face(15),AutoSize=false};pause.SetBounds(410,332,470,31);Controls.Add(pause);
   Lab("SAVE TO",52,411,91,29,13,grey,true);
   output=Lab(destination,146,411,626,29,15,paper);
   folder=Btn("Change",773,407,108,36,ChangeFolder);
   status=Lab("Ready for a song",33,467,718,33,19,paper,true);
   percent=Lab("",827,467,77,33,18,mint,true);percent.TextAlign=ContentAlignment.MiddleRight;
   sub=Lab("Get a karaoke MP4, a backing MP3 and editable timed lyrics.",33,508,867,34,14,grey);
   reset=Btn("Play MP3",34,558,117,49,()=>{Stop();OpenFile(project.PathFor("Instrumental.mp3"));});
   edit=Btn("Edit lyrics",161,558,120,49,Edit);
   play=Btn("Play video",291,558,122,49,()=>OpenFile(project.PathFor("Karaoke.mp4")));
   open=Btn("Show folder",423,558,141,49,()=>OpenFile(project.Folder));
   go=Btn("Make karaoke",591,558,313,49,Start,true);
   DragEnter+=(o,e)=>{if(task==null && e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
   DragDrop+=(o,e)=>{var files=(string[])e.Data.GetData(DataFormats.FileDrop);if(files!=null&&files.Length>0)Pick(files[0]);};
   FormClosing+=(o,e)=>{Player.Stop();if(task!=null){task.Cancel();stopping=true;e.Cancel=true;}};
   var clock=new System.Windows.Forms.Timer{Interval=350};clock.Tick+=(o,e)=>{if(playing&&Player.Status("mode")!="playing")Stop();};clock.Start();
   FormClosed+=(o,e)=>{clock.Dispose();if(art!=null)art.Dispose();};
   State();
  }
  protected override void OnPaint(PaintEventArgs e){
   base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
   Box(g,32,98,330,291,card);Box(g,388,98,516,291,card);Box(g,32,396,872,59,card);
   Color a=Video.Accent(Theme());
   using(var b=new SolidBrush(a))for(int j=0;j<5;j++){int h=new[]{13,26,38,20,29}[j];g.FillRectangle(b,34+7*j,48-h/2,4,h);}
   Box(g,34,501,870,4,field);Box(g,34,501,(int)(8.7*progress),4,a);
   int left=53;
   if(art!=null){g.DrawImage(art,52,155,71,71);left+=84;}
   using(var b=new LinearGradientBrush(new Point(left,190),new Point(345,190),a,Color.FromArgb(147,137,243))){
    int n=(342-left)/5;
    for(int j=0;j<n;j++){double r=(double)j/n;int h=3+(int)(61*Math.Abs(Math.Sin(12*r)*Math.Sin(3.141*r))*(.45+.55*Math.Abs(Math.Cos(j*1.18))));g.FillRectangle(b,left+j*5,190-h/2,3,h);}
   }
  }
  string Theme(){return theme==null||theme.SelectedIndex==0?"Aurora":theme.SelectedIndex==1?"Amber":"Orchid";}
  void OpenFile(string file){Process.Start(new ProcessStartInfo(file){UseShellExecute=true});}
  void Stop(){Player.Stop();playing=false;preview.Text="Preview";}
  void Toggle(){if(playing){Stop();return;}Player.Play(path);playing=true;preview.Text="Stop";}
  void State(){
   bool ready=task==null,has=project!=null,selected=path!=null;
   foreach(Control c in new Control[]{choose,load,reset,theme,format})c.Enabled=ready;
   foreach(Control c in new Control[]{folder,quality,import,pause,language})c.Enabled=ready&&!has;
   language.Enabled&=lrc==null;
   preview.Enabled=ready&&selected;edit.Enabled=open.Enabled=ready&&has;
   play.Enabled=ready&&has&&File.Exists(project.PathFor("Karaoke.mp4"))&&!stale;
   go.Enabled=!ready||has||selected;go.Text=!ready?"Cancel conversion":has?"Render video":"Make karaoke";
   reset.Visible=has;choose.Text=has?"Change song":"Choose MP3";
   output.Text=has?project.Folder:destination;
   lyricLabel.Text=has?project.Lines.Count+" timed lines":lrc==null?"Automatic transcription":Path.GetDirectoryName(lrc)==Path.Combine(Studio.Home,"timings")?"Matched lyrics  ·  exact recording":Path.GetFileName(lrc);
   import.Text=lrc==null?"Use LRC":"Clear LRC";
   import.Visible=pause.Visible=!has;
   if(has){info.Text=(path==project.Original?"Original":"Instrumental")+"   ·   "+Studio.Clock(project.Duration);track.Text=project.Title;}
   Invalidate();
  }
  void SetArt(string f){if(art!=null)art.Dispose();art=null;if(f!=null && File.Exists(f))try{using(var im=Image.FromFile(f))art=new Bitmap(im,100,100);}catch{}Invalidate();}
  void Progress(int n,string text){progress=n;status.Text=text;percent.Text=n<=0?"":n+"%";Invalidate(new Rectangle(32,499,876,9));}
  public void Pick(string f){
   if(f==null||task!=null)return;
   if(!File.Exists(f)||!f.EndsWith(".mp3",StringComparison.OrdinalIgnoreCase)){Warn("Choose a single MP3 file.");return;}
   Stop();project=null;lrc=null;stale=false;path=Path.GetFullPath(f);SetArt(null);
   string caption=Path.GetFileNameWithoutExtension(f);
   track.Font=Face(caption.Length>20?16:20,true);track.Text=caption;
   info.Text="MP3   ·   "+(new FileInfo(f).Length/1048576.0).ToString("0.0")+" MB   ·   Local file";

   Progress(0,"Ready to convert");sub.Text=lrc==null?"Preview the recording first. Automatic lyrics may need corrections.":"Saved timings match this MP3. Clear LRC to transcribe it again instead.";State();
  }
  void ChangeFolder(){using(var d=new FolderBrowserDialog{Description="Choose the parent folder for new karaoke projects",SelectedPath=Directory.Exists(destination)?destination:Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)})if(d.ShowDialog()==DialogResult.OK){destination=d.SelectedPath;State();}}
  void Import(){if(lrc!=null)lrc=null;else lrc=Choose("Timed lyrics|*.lrc");State();}
  void OpenProject(){var f=Choose("Singlight project|*.singlight");if(f!=null)LoadSong(f);}
  public void LoadSong(string f){
   var p=Project.Open(f);Stop();project=p;path=p.PathFor("Instrumental.mp3");lrc=null;stale=false;
   format.SelectedIndex=p.Height==720?1:0;theme.SelectedIndex=p.Theme=="Amber"?1:p.Theme=="Orchid"?2:0;
   SetArt(p.PathFor("Cover.png"));Progress(0,"Project open");sub.Text="Edit the lyrics or change the video settings, then render again using the saved backing track.";State();
  }
  void Edit(){
   Stop();using(var d=new Editor(project))if(d.ShowDialog(this)==DialogResult.OK){stale=true;Progress(0,"Lyrics saved");sub.Text="Render the updated video. The existing video will be replaced when the export finishes.";State();}
  }
  async void Start(){
   if(task!=null){task.Cancel();go.Enabled=false;status.Text="Cancelling…";return;}
   if(project==null&&path==null)return;
   if(project!=null && File.Exists(project.PathFor("Karaoke.mp4")) && MessageBox.Show(this,"Replace this project's Karaoke.mp4 with the new render? The original recording will stay unchanged.","Singlight",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
   Stop();
   bool analyze=project==null,review=analyze&&pause.Checked,hq=quality.SelectedIndex==1;
   string lang=codes[language.SelectedIndex],t=Theme();int height=format.SelectedIndex==0?1080:720;
   task=new CancellationTokenSource();var ct=task.Token;
   State();Progress(0,"Starting");sub.Text="Processing locally. You can keep using your PC while Singlight works.";
   var job=new Studio{Cancel=ct,Song=project,Report=(n,m)=>{if(!ct.IsCancellationRequested)BeginInvoke((Action)(()=>{if(task!=null&&!ct.IsCancellationRequested)Progress(n,m);}));}};
   bool success=false;
   try{
    await Task.Run(()=>{
     if(analyze)job.Separate(path,destination,hq,lang,lrc,t,height);
     job.Song.Theme=t;job.Song.Height=height;
     if(!review)job.Render(job.Song,analyze?80:1);
    });
    success=true;stale=review;Progress(100,review?"Ready to review":"Your karaoke video is ready");
    sub.Text=review?"Check the lyrics before rendering.":"Use Play video to watch it, or Edit lyrics to fine-tune a line.";
   }catch(OperationCanceledException){Progress(0,"Conversion cancelled");sub.Text="Your original MP3 is unchanged.";}
   catch(Exception ex){Progress(0,"Conversion paused");sub.Text=ex.Message;Warn(ex.Message);}
   finally{
    if(job.Song!=null&&File.Exists(job.Song.PathFor("Instrumental.mp3"))){
     project=job.Song;SetArt(project.PathFor("Cover.png"));
     if(!File.Exists(project.PathFor("Song.singlight")))try{project.Save();}catch{}
    }
    task.Dispose();task=null;State();
   }
   if(stopping){Close();return;}
   if(success&&review)Edit();
  }
 }
 class App {
  [STAThread] static void Main(string[] args){
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   try{
    if(!Setup.Ready())return;
    using(var win=new MainWindow()){
     if(args.Length>0){if(args[0].EndsWith(".singlight",StringComparison.OrdinalIgnoreCase))win.LoadSong(args[0]);else win.Pick(args[0]);}
     Application.Run(win);
    }
   }catch(Exception e){MessageBox.Show(e.Message,"Singlight");}
  }
 }
}

