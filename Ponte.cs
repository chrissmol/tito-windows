using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
namespace Tito {
// Ponte com a central (tablet/celular de parede): manda o estado do foco e da agenda por POST e aceita "foco/pausar" da central.
// Liga só se existir Dados\ponte.txt (linha 1: endereço da central, ex. http://127.0.0.1:8080; linha 2: chave). Sem o arquivo, não faz nada.
public partial class App {
 static string ponteUrl,ponteKey,ponteLast="";static DateTime ponteAt=DateTime.MinValue;static bool ponteInit;static HttpListener ponteSrv;
 const int PontePorta=8787;
 static string Js(string s){return "\""+(s??"").Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," ")+"\"";}
 static void PonteTick(){
  if(secondary||uiTest)return;
  if(!ponteInit){ponteInit=true;try{var f=Path.Combine(dataDir,"ponte.txt");if(File.Exists(f)){var l=File.ReadAllLines(f);if(l.Length>=2&&l[0].StartsWith("http")&&l[1].Trim().Length>0){ponteUrl=l[0].Trim().TrimEnd('/');ponteKey=l[1].Trim();PonteListen();}}}catch{}}
  if(ponteUrl==null)return;
  var nx=NextAgenda();
  // fim em epoch ms: a central conta o tempo sozinha, então só manda de novo quando algo muda (ou a cada 10 s para provar que está vivo).
  long fim=running?(long)(end-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalMilliseconds:0;
  string json="{\"foco\":"+(running&&!onBreak?"true":"false")+",\"pausa\":"+(running&&onBreak?"true":"false")+",\"fim\":"+fim+",\"resta\":"+(int)remaining+",\"ciclos\":"+focusCycles+",\"dnd\":"+(doNotDisturb?"true":"false")+",\"hoje\":"+(int)(focusToday/60)+",\"prox\":"+(nx==null?"null":"{\"h\":"+Js(nx[1])+",\"t\":"+Js(nx[2])+"}")+"}";
  var now=DateTime.UtcNow;if(json==ponteLast&&(now-ponteAt).TotalSeconds<10)return;
  if((now-ponteAt).TotalSeconds<1)return;ponteLast=json;ponteAt=now;
  try{var c=new WebClient();c.Headers[HttpRequestHeader.ContentType]="application/json";c.UploadStringAsync(new Uri(ponteUrl+"/tito/estado?k="+Uri.EscapeDataString(ponteKey)),"POST",json);}catch{}
 }
 // A central (servidor no mesmo PC) chama http://127.0.0.1:8787/?c=foco|pausar com o cabeçalho X-Chave. Só escuta em 127.0.0.1.
 static void PonteListen(){
  try{ponteSrv=new HttpListener();ponteSrv.Prefixes.Add("http://127.0.0.1:"+PontePorta+"/");ponteSrv.Start();}catch{ponteSrv=null;return;}
  var t=new Thread(()=>{while(ponteSrv!=null&&ponteSrv.IsListening){HttpListenerContext cx;try{cx=ponteSrv.GetContext();}catch{break;}
   int code=200;try{
    if(cx.Request.Headers["X-Chave"]!=ponteKey)code=401;
    else{var c=cx.Request.QueryString["c"];var mq=cx.Request.QueryString["m"];
     if(c=="foco")Application.Current.Dispatcher.BeginInvoke(new Action(()=>{if(!running||onBreak){onBreak=false;int m;CmdFocus(int.TryParse(mq,out m)?Math.Max(5,Math.Min(MaxFocusMin,m)):25);}}));
     else if(c=="pausar")Application.Current.Dispatcher.BeginInvoke(new Action(()=>CmdPauseFocus()));
     else code=400;}
   }catch{code=500;}
   try{cx.Response.StatusCode=code;cx.Response.Close();}catch{}}}){IsBackground=true};t.Start();
 }
}
}
