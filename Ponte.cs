using System;
using System.IO;
using System.Net;
using System.Collections;
using System.Collections.Generic;
using Microsoft.Win32;
namespace Tito {
// Ponte PC -> central (tablet de parede). O Tito só manda eventos; a central reage com animações e não tem tela do Tito.
// Opcional: só liga se existir Dados\ponte.txt (linha 1: endereço da central, ex. http://127.0.0.1:8080; linha 2: chave).
// Eventos (POST /tito/evento): foco_inicio{min}, foco_fim, foco_parou, pausa_inicio{min}, lembrete{title,h}, agenda{title,h,em}, tarefa_fim, tarefa_aviso, dia, bateria{pct}, download{title}, claude{st}, pc_sleep, pc_wake, chegada, alerta{title,h}, jogo_inicio, jogo_fim.
// Central -> PC: GET /central/eventos?desde=ID a cada 2 s vira uma cápsula curta (tablet_bateria, pc_off, pc_on, modo).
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
      else if(t=="modo"&&DateTime.UtcNow>ponteModoIgnora)PonteShow(st=="dormir"?"Central dormindo":"Central acordou",Theme.Ok);}
     ponteCen=id;}catch{}};
   c.DownloadStringAsync(new Uri(ponteUrl+"/central/eventos?k="+Uri.EscapeDataString(ponteKey)+"&desde="+Math.Max(0,ponteCen)));}catch{ponteCenBusy=false;}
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
  if(!ponteInit){ponteInit=true;try{var f=Path.Combine(dataDir,"ponte.txt");if(File.Exists(f)){var l=File.ReadAllLines(f);if(l.Length>=2&&l[0].StartsWith("http")&&l[1].Trim().Length>0){ponteUrl=l[0].Trim().TrimEnd('/');ponteKey=l[1].Trim();PonteDownloads();PonteSistema();}}}catch{}}
  if(ponteUrl==null)return;
  PonteCentral();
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
