using System;
using System.IO;
using System.Net;
using System.Collections;
using System.Collections.Generic;
using Microsoft.Win32;
namespace Tito {
// Ponte PC -> central (tablet de parede). O Tito só manda eventos; a central reage com animações e não tem tela do Tito.
// Opcional: só liga se existir Dados\ponte.txt (linha 1: endereço da central, ex. http://127.0.0.1:8080; linha 2: chave).
// Eventos (POST /tito/evento): foco_inicio{min}, foco_fim, foco_parou, pausa_inicio{min}, lembrete{title,h}, agenda{title,h,em}, tarefa_fim, tarefa_aviso, dia, bateria{pct}, download{title}, claude{st}, pc_sleep, pc_wake, chegada, alerta{title,h}, jogo_inicio, jogo_fim, timer{min}, timer_fim{min}, timer_parou, build_ok/build_falha{title,h}, remedio/agua{title,h}, resumo_sem{min}.
// Opcional na linha 3 de ponte.txt: projetos=C:\pasta (vigia build.log, msbuild.log, compilar.log, *.trx e bin\*.exe|dll). Lembretes de saúde: Dados\lembretes-saude.txt, uma linha "HH:mm agua" ou "HH:mm remedio Nome".
// Central -> PC: GET /central/eventos?desde=ID a cada 2 s vira uma cápsula curta (tablet_bateria, pc_off, pc_on, modo) ou ação (ok{k}: confirma lembrete; cmd{c}: lock, mute, foco).
public partial class App {
 static string ponteUrl,ponteKey;static bool ponteInit,ponteRun,ponteBreak;static int ponteCycles=-1;static DateTime ponteLastAgenda=DateTime.MinValue;
 static readonly HashSet<string> ponteSent=new HashSet<string>();static bool ponteBat;static string ponteDia="";static FileSystemWatcher ponteDl;static DateTime ponteDlAt=DateTime.MinValue;
 static long ponteCen=-1;static bool ponteCenBusy,ponteAlerta,ponteJogo;static DateTime ponteCenAt=DateTime.MinValue,ponteModoIgnora=DateTime.MinValue,ponteMsgAt=DateTime.MinValue,ponteJogoAt=DateTime.MinValue;static string ponteMsgTxt,ponteMsgHex,ponteClaudeSt="";
 static void PonteClaude(string st){if(ponteUrl==null||st==ponteClaudeSt)return;ponteClaudeSt=st;PonteEvento("claude","\"st\":"+Js(st));}
 static string PonteMsg(out string hex){hex=ponteMsgHex;if(ponteMsgTxt==null||DateTime.UtcNow>ponteMsgAt||contextHidden)return null;return ponteMsgTxt;}
 static void PonteShow(string txt,string hex){ponteMsgTxt=txt;ponteMsgHex=hex;ponteMsgAt=DateTime.UtcNow.AddSeconds(6);}
 // Energia/sessão do PC: o modo dormir/acordar que o próprio Tito causa volta pela central e é ignorado por 30 s.
 static void PonteSistema(){
  SystemEvents.PowerModeChanged+=(o,e)=>{if(e.Mode==PowerModes.Suspend){ponteModoIgnora=DateTime.UtcNow.AddSeconds(30);PonteEvento("pc_sleep","");}else if(e.Mode==PowerModes.Resume){ponteModoIgnora=DateTime.UtcNow.AddSeconds(30);PonteEvento("pc_wake","");}};
  SystemEvents.SessionSwitch+=(o,e)=>{if(e.Reason==SessionSwitchReason.SessionUnlock)PonteEvento("chegada","");};
 }
 static void PonteCentral(){
  if(ponteCenBusy||(DateTime.UtcNow-ponteCenAt).TotalSeconds<2)return;ponteCenAt=DateTime.UtcNow;ponteCenBusy=true;
  try{var c=new WebClient();c.Encoding=System.Text.Encoding.UTF8;
   c.DownloadStringCompleted+=(o,e)=>{ponteCenBusy=false;if(e.Error!=null||e.Cancelled)return;
    try{var d=json.Deserialize<Dictionary<string,object>>(e.Result);long id=Convert.ToInt64(d["id"]);bool first=ponteCen<0;
     if(!first)foreach(Dictionary<string,object> ev in (ArrayList)d["ev"]){
      string t=Convert.ToString(ev["t"]),st=ev.ContainsKey("st")?Convert.ToString(ev["st"]):"";
      if(t=="tablet_bateria")PonteShow("Tablet "+Convert.ToString(ev["pct"])+"%",Theme.Warn);
      else if(t=="pc_off")PonteShow("Central sem conexão",Theme.Warn);
      else if(t=="pc_on")PonteShow("Central voltou",Theme.Ok);
      else if(t=="ok")PonteConfirma(ev.ContainsKey("k")?Convert.ToString(ev["k"]):"");
      else if(t=="ponte")PonteShow("Chegou do "+(st=="mac"?"Mac":"Windows")+(ev.ContainsKey("k")&&Convert.ToString(ev["k"])=="arq"?": arquivo":""),Theme.Ok);
      else if(t=="cmd")PonteCmd(ev.ContainsKey("c")?Convert.ToString(ev["c"]):"");
      else if(t=="modo"&&DateTime.UtcNow>ponteModoIgnora)PonteShow(st=="dormir"?"Central dormindo":"Central acordou",Theme.Ok);}
     ponteCen=id;}catch{}};
   c.DownloadStringAsync(new Uri(ponteUrl+"/central/eventos?k="+Uri.EscapeDataString(ponteKey)+"&desde="+Math.Max(0,ponteCen)));}catch{ponteCenBusy=false;}
 }
 // ---- timer rápido, build/testes, lembretes de saúde, resumo semanal e comandos da central
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool LockWorkStation();
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
 static DateTime ponteTimerEnd=DateTime.MinValue,ponteProjAt=DateTime.MinValue,ponteSaudeCheck=DateTime.MinValue;static int ponteTimerMin,ponteFocoMin=-1;static FileSystemWatcher ponteProj;static string ponteProjRoot;
 static readonly Dictionary<string,DateTime> ponteSaudePend=new Dictionary<string,DateTime>();static readonly HashSet<string> ponteSaudeTries=new HashSet<string>();
 static void PonteTimer(int min){ponteTimerMin=min;ponteTimerEnd=DateTime.UtcNow.AddMinutes(min);PonteEvento("timer","\"min\":"+min);CmdDone();}
 static void PonteTimerParar(){if(ponteTimerEnd==DateTime.MinValue)return;ponteTimerEnd=DateTime.MinValue;PonteEvento("timer_parou","");CmdDone();}
 static void PonteProjetos(string root){
  try{if(!Directory.Exists(root))return;ponteProjRoot=root;ponteProj=new FileSystemWatcher(root){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName,EnableRaisingEvents=true};
   FileSystemEventHandler h=(o,e)=>{string n=Path.GetFileName(e.FullPath).ToLowerInvariant(),ext=Path.GetExtension(n);bool log=n=="build.log"||n=="msbuild.log"||n=="compilar.log",trx=ext==".trx",bin=(ext==".exe"||ext==".dll")&&e.FullPath.ToLowerInvariant().Contains("\\bin\\");
    if(!(log||trx||bin)||(DateTime.UtcNow-ponteProjAt).TotalSeconds<5)return;ponteProjAt=DateTime.UtcNow;
    string rel=e.FullPath.Substring(root.Length).TrimStart('\\'),proj=rel.Split('\\')[0];
    System.Threading.ThreadPool.QueueUserWorkItem(x=>{try{System.Threading.Thread.Sleep(1500);bool fail=false;string what=bin?"Compilou":"Testes";
     if(log||trx){string t=File.ReadAllText(e.FullPath);fail=trx?t.Contains("outcome=\"Failed\""):(t.Contains(": error ")||t.Contains("Falha ao compilar"));if(log)what="Compilação";}
     PonteEvento(fail?"build_falha":"build_ok","\"title\":"+Js(fail?what+" falhou":what+(bin?"":" passaram")+(log?" concluída":""))+",\"h\":"+Js(proj));}catch{}});};
   ponteProj.Changed+=h;ponteProj.Created+=h;}catch{}
 }
 // Lembretes de saúde: cada linha sai uma vez por dia no minuto marcado; sem toque na central, repete uma vez após 10 min.
 static void PonteSaude(DateTime now){
  if((now-ponteSaudeCheck).TotalSeconds<20)return;ponteSaudeCheck=now;
  try{var f=Path.Combine(dataDir,"lembretes-saude.txt");if(File.Exists(f))foreach(var ln in File.ReadAllLines(f)){var p=ln.Trim().Split(new[]{' '},3);if(p.Length<2||p[0]!=now.ToString("HH:mm"))continue;string k=p[1].ToLowerInvariant();if(k!="agua"&&k!="remedio")continue;
    string key=now.ToString("yyyy-MM-dd ")+ln.Trim();if(!ponteSent.Add("s"+key))continue;ponteSaudePend[key]=DateTime.UtcNow;PonteEvento(k,"\"title\":"+Js(p.Length>2?p[2]:(k=="agua"?"Hora de beber água":"Hora do remédio"))+",\"h\":"+Js(p[0]));}
   foreach(var key in new List<string>(ponteSaudePend.Keys))if((DateTime.UtcNow-ponteSaudePend[key]).TotalMinutes>=10){if(ponteSaudeTries.Add(key)){var p=key.Substring(11).Split(new[]{' '},3);ponteSaudePend[key]=DateTime.UtcNow;PonteEvento(p[1].ToLowerInvariant(),"\"title\":"+Js(p.Length>2?p[2]:"Lembrete")+",\"h\":"+Js(p[0]));}else ponteSaudePend.Remove(key);}}catch{}
 }
 static void PonteConfirma(string k){var del=new List<string>();foreach(var key in ponteSaudePend.Keys)if(key.Substring(11).Split(' ')[1].ToLowerInvariant()==k)del.Add(key);foreach(var key in del)ponteSaudePend.Remove(key);PonteShow("Anotado",Theme.Ok);}
 static void PonteCmd(string c){
  if(c=="lock"){PonteShow("Bloqueando o PC",Theme.Ok);LockWorkStation();}
  else if(c=="mute"){keybd_event(0xAD,0,0,UIntPtr.Zero);keybd_event(0xAD,0,2,UIntPtr.Zero);PonteShow("Som alternado",Theme.Ok);}
  else if(c=="foco"){if(running)CmdPauseFocus();else CmdFocus(25);PonteShow(running?"Foco iniciado":"Foco pausado",Theme.Ok);}
 }
 // Foco por dia (últimos 8 dias) para o resumo de domingo; só grava quando o minuto muda.
 static void PonteFoco(){int m=(int)(focusToday/60);if(m==ponteFocoMin||focusDay=="")return;ponteFocoMin=m;
  try{var f=Path.Combine(dataDir,"ponte-foco.txt");var d=new Dictionary<string,int>();if(File.Exists(f))foreach(var s in File.ReadAllLines(f)){var p=s.Split('|');int v;if(p.Length==2&&Int32.TryParse(p[1],out v))d[p[0]]=v;}
   d[focusDay]=m;var lim=DateTime.Now.AddDays(-8).ToString("yyyy-MM-dd");var o=new List<string>();foreach(var k in d)if(String.CompareOrdinal(k.Key,lim)>=0)o.Add(k.Key+"|"+k.Value);File.WriteAllLines(f,o.ToArray());}catch{}}
 static int PonteFocoSemana(){int sum=0;try{var f=Path.Combine(dataDir,"ponte-foco.txt");if(!File.Exists(f))return 0;var now=DateTime.Now;string mon=now.Date.AddDays(-(((int)now.DayOfWeek+6)%7)).ToString("yyyy-MM-dd");
   foreach(var s in File.ReadAllLines(f)){var p=s.Split('|');int v;if(p.Length==2&&String.CompareOrdinal(p[0],mon)>=0&&Int32.TryParse(p[1],out v))sum+=v;}}catch{}return sum;}
 // Ponte Windows-Mac: só manda o texto copiado se existir Dados\ponte-clip.txt (opt-in). Gerenciador de senhas e pausa já foram filtrados em ClipboardTick.
 static void PonteClip(string text){
  if(ponteUrl==null||!File.Exists(Path.Combine(dataDir,"ponte-clip.txt")))return;
  try{var c=new WebClient();c.Encoding=System.Text.Encoding.UTF8;c.UploadStringAsync(new Uri(ponteUrl+"/ponte/clip?k="+Uri.EscapeDataString(ponteKey)),"POST",text);}catch{}
 }
 static string Js(string s){return "\""+(s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," ")+"\"";}
 static void PonteEvento(string t,string extra){
  if(ponteUrl==null)return;
  try{var c=new WebClient();c.Headers[HttpRequestHeader.ContentType]="application/json";c.UploadStringAsync(new Uri(ponteUrl+"/tito/evento?k="+Uri.EscapeDataString(ponteKey)),"POST","{\"t\":"+Js(t)+(extra==""?"":","+extra)+"}");}catch{}
 }
 // Download concluído: o navegador renomeia .crdownload/.part para o nome final na pasta Downloads.
 static void PonteDownloads(){
  try{var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");if(!Directory.Exists(dir))return;
   ponteDl=new FileSystemWatcher(dir){NotifyFilter=NotifyFilters.FileName,EnableRaisingEvents=true};
   ponteDl.Renamed+=(o,e)=>{var old=Path.GetExtension(e.OldName).ToLowerInvariant();var neu=Path.GetExtension(e.Name).ToLowerInvariant();
    if((old==".crdownload"||old==".part"||old==".download"||old==".opdownload")&&neu!=old&&(DateTime.UtcNow-ponteDlAt).TotalSeconds>3){ponteDlAt=DateTime.UtcNow;PonteEvento("download","\"title\":"+Js(e.Name));}};}catch{}
 }
 static void PonteTick(){
  if(secondary||uiTest)return;
  if(!ponteInit){ponteInit=true;try{var f=Path.Combine(dataDir,"ponte.txt");if(File.Exists(f)){var l=File.ReadAllLines(f);if(l.Length>=2&&l[0].StartsWith("http")&&l[1].Trim().Length>0){ponteUrl=l[0].Trim().TrimEnd('/');ponteKey=l[1].Trim();PonteDownloads();PonteSistema();if(l.Length>=3&&l[2].StartsWith("projetos="))PonteProjetos(l[2].Substring(9).Trim());}}}catch{}}
  if(ponteUrl==null)return;
  PonteCentral();PonteFoco();PonteSaude(DateTime.Now);
  if(ponteTimerEnd!=DateTime.MinValue&&DateTime.UtcNow>=ponteTimerEnd){ponteTimerEnd=DateTime.MinValue;PonteEvento("timer_fim","\"min\":"+ponteTimerMin);PonteShow("Timer de "+ponteTimerMin+" min acabou",Theme.Warn);}
  // alerta de CPU/RAM (uma vez por episódio) e jogo/tela cheia (estável por 10 s)
  string ah;string al=PcAlert(out ah);if(al!=null&&!ponteAlerta){ponteAlerta=true;PonteEvento("alerta","\"title\":"+Js(al)+",\"h\":"+Js(DateTime.Now.ToString("HH:mm")));}else if(al==null)ponteAlerta=false;
  if(contextHidden!=ponteJogo){if(ponteJogoAt==DateTime.MinValue)ponteJogoAt=DateTime.UtcNow;else if((DateTime.UtcNow-ponteJogoAt).TotalSeconds>=10){ponteJogo=contextHidden;ponteJogoAt=DateTime.MinValue;PonteEvento(ponteJogo?"jogo_inicio":"jogo_fim","");}}else ponteJogoAt=DateTime.MinValue;
  // foco/pausa: compara com o estado anterior
  if(ponteCycles<0){ponteCycles=focusCycles;ponteRun=running;ponteBreak=onBreak;}
  if(running!=ponteRun||onBreak!=ponteBreak){
   if(running&&!onBreak)PonteEvento("foco_inicio","\"min\":"+(int)Math.Round(remaining/60));
   else if(running&&onBreak)PonteEvento("pausa_inicio","\"min\":"+(int)Math.Round(remaining/60));
   else if(!running&&focusCycles>ponteCycles)PonteEvento("foco_fim","\"ciclos\":"+focusCycles);
   else if(!running&&!ponteBreak)PonteEvento("foco_parou","");
   ponteRun=running;ponteBreak=onBreak;ponteCycles=focusCycles;
  }
  // bateria baixa do PC (só desktop sem bateria não dispara) e primeiro uso do dia (uma vez por data, depois das 5h)
  if(batteryLow&&!ponteBat){ponteBat=true;int pct=-1;try{pct=(int)Math.Round(System.Windows.Forms.SystemInformation.PowerStatus.BatteryLifePercent*100);}catch{}PonteEvento("bateria",pct>=0?"\"pct\":"+pct:"");}else if(!batteryLow)ponteBat=false;
  var hoje=DateTime.Now.ToString("yyyy-MM-dd");
  if(DateTime.Now.DayOfWeek==DayOfWeek.Sunday&&DateTime.Now.Hour>=18&&ponteSent.Add("r"+hoje)){var rf=Path.Combine(dataDir,"ponte-resumo.txt");try{if(!(File.Exists(rf)&&File.ReadAllText(rf).Trim()==hoje)){File.WriteAllText(rf,hoje);PonteEvento("resumo_sem","\"min\":"+PonteFocoSemana());}}catch{}}
  if(DateTime.Now.Hour>=5&&ponteDia!=hoje){ponteDia=hoje;var fd=Path.Combine(dataDir,"ponte-dia.txt");try{if(!(File.Exists(fd)&&File.ReadAllText(fd).Trim()==hoje)){File.WriteAllText(fd,hoje);PonteEvento("dia","");}}catch{}}
 // agenda/lembretes: confere a cada 20 s; cada item só sai uma vez (lista em memória)
  var now=DateTime.Now;if((now-ponteLastAgenda).TotalSeconds<20)return;ponteLastAgenda=now;
  foreach(var p in AgendaEntries()){var at=AgendaAt(p);if(at==DateTime.MinValue)continue;
   var key=String.Join("|",p);
   if(at<=now&&now-at<=TimeSpan.FromMinutes(2)&&ponteSent.Add("l"+key))PonteEvento("lembrete","\"title\":"+Js(p[2])+",\"h\":"+Js(p[1]));
   else if(at>now&&at-now<=TimeSpan.FromMinutes(10)&&ponteSent.Add("a"+key))PonteEvento("agenda","\"title\":"+Js(p[2])+",\"h\":"+Js(p[1])+",\"em\":"+(int)Math.Ceiling((at-now).TotalMinutes));}
 }
}
}
