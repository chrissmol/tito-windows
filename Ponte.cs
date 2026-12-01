using System;
using System.IO;
using System.Net;
using System.Collections.Generic;
namespace Tito {
// Ponte PC -> central (tablet de parede). O Tito só manda eventos; a central reage com animações e não tem tela do Tito.
// Opcional: só liga se existir Dados\ponte.txt (linha 1: endereço da central, ex. http://127.0.0.1:8080; linha 2: chave).
// Eventos (POST /tito/evento): foco_inicio{min}, foco_fim, foco_parou, pausa_inicio{min}, lembrete{t,h}, agenda{t,h,em}, tarefa_fim, tarefa_aviso.
public partial class App {
 static string ponteUrl,ponteKey;static bool ponteInit,ponteRun,ponteBreak;static int ponteCycles=-1;static DateTime ponteLastAgenda=DateTime.MinValue;
 static readonly HashSet<string> ponteSent=new HashSet<string>();
 static string Js(string s){return "\""+(s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," ")+"\"";}
 static void PonteEvento(string t,string extra){
  if(ponteUrl==null)return;
  try{var c=new WebClient();c.Headers[HttpRequestHeader.ContentType]="application/json";c.UploadStringAsync(new Uri(ponteUrl+"/tito/evento?k="+Uri.EscapeDataString(ponteKey)),"POST","{\"t\":"+Js(t)+(extra==""?"":","+extra)+"}");}catch{}
 }
 static void PonteTick(){
  if(secondary||uiTest)return;
  if(!ponteInit){ponteInit=true;try{var f=Path.Combine(dataDir,"ponte.txt");if(File.Exists(f)){var l=File.ReadAllLines(f);if(l.Length>=2&&l[0].StartsWith("http")&&l[1].Trim().Length>0){ponteUrl=l[0].Trim().TrimEnd('/');ponteKey=l[1].Trim();}}}catch{}}
  if(ponteUrl==null)return;
  // foco/pausa: compara com o estado anterior
  if(ponteCycles<0){ponteCycles=focusCycles;ponteRun=running;ponteBreak=onBreak;}
  if(running!=ponteRun||onBreak!=ponteBreak){
   if(running&&!onBreak)PonteEvento("foco_inicio","\"min\":"+(int)Math.Round(remaining/60));
   else if(running&&onBreak)PonteEvento("pausa_inicio","\"min\":"+(int)Math.Round(remaining/60));
   else if(!running&&focusCycles>ponteCycles)PonteEvento("foco_fim","\"ciclos\":"+focusCycles);
   else if(!running&&!ponteBreak)PonteEvento("foco_parou","");
   ponteRun=running;ponteBreak=onBreak;ponteCycles=focusCycles;
  }
  // agenda/lembretes: confere a cada 20 s; cada item só sai uma vez (lista em memória)
  var now=DateTime.Now;if((now-ponteLastAgenda).TotalSeconds<20)return;ponteLastAgenda=now;
  foreach(var p in AgendaEntries()){var at=AgendaAt(p);if(at==DateTime.MinValue)continue;
   var key=String.Join("|",p);
   if(at<=now&&now-at<=TimeSpan.FromMinutes(2)&&ponteSent.Add("l"+key))PonteEvento("lembrete","\"title\":"+Js(p[2])+",\"h\":"+Js(p[1]));
   else if(at>now&&at-now<=TimeSpan.FromMinutes(10)&&ponteSent.Add("a"+key))PonteEvento("agenda","\"title\":"+Js(p[2])+",\"h\":"+Js(p[1])+",\"em\":"+(int)Math.Ceiling((at-now).TotalMinutes));}
 }
}
}
