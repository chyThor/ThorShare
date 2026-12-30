// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
//! Standalone worker: only JSON Lines crosses the desktop process boundary.
mod contacts;
mod visibility;
use visibility::{Mode,Policy};
mod outgoing;
use nekodrop_huaweishare::{
    discovery::{self, Net, Peer, PORT},

    identity::Identity,
    receive, selftest,
};
use serde_json::{json, Value};
use std::{
    collections::HashMap,
    io::{self, BufRead},
    net::{Ipv4Addr, SocketAddr, SocketAddrV4},
    path::PathBuf,
    sync::Arc,
    time::{Duration, Instant},
};
use tokio::{
    net::{TcpStream, UdpSocket},
    sync::{mpsc, oneshot},
    task::JoinSet,
    time::{interval, timeout},
};
use uuid::Uuid;

fn emit(event: &str, mut data: Value) {
    data["event"] = event.into();
    data["protocol"] = "huawei".into();
    println!("{data}");
}
struct Host {
    me: Arc<Identity>,
    name: String,
    folder: PathBuf,
    net: Net,
    port: u16,
    contacts: Option<Arc<contacts::Contacts>>,
}
impl Host{
    fn remember(&self,peer:&Peer,key:[u8;32]){
        if let Some(book)=&self.contacts{
            if let Err(e)=book.remember(peer,key){eprintln!("contact save: {e}");}
            emit("contacts",json!({"count":book.count()}));
        }
    }
}
struct Active {
    admitted:Mode,
    id: String,
    stop: oneshot::Sender<()>,
    answer: Option<oneshot::Sender<bool>>,
}
impl Host {
    async fn receive(
        &self,
        stream: TcpStream,
        phone: Ipv4Addr,
        from: Option<Peer>,
        pin: Option<String>,
        id: &str,
        answer: oneshot::Receiver<bool>,
        stop: oneshot::Receiver<()>,
    ) {
        let sender=from.as_ref().map(|p|p.name.as_str()).unwrap_or_default();
        let mut session_key=None;
        let job = receive::Job {
            me: &self.me,
            name: &self.name,
            local: self.net.address,
            phone,
            folder: &self.folder,
        };
        let ask = |count: usize, total: u64| async move {
            if count>100 || total>2_147_483_648 {emit("limit",json!({"id":id}));return false;}
            emit(
                "asked",
                json!({"id":id,"ip":phone,"local":self.net.address,"sender":sender,"model":"Huawei","waits":true,"contact":false,"total":total,
        "files":vec![json!({"name":"","type":""});count.min(999)]}),
            );
            matches!(timeout(Duration::from_secs(45), answer).await, Ok(Ok(true)))
        };
        let mut last=Instant::now()-Duration::from_secs(1);
        let progress=|done:u64,total:u64| {
            if done==total || last.elapsed()>=Duration::from_millis(100){
                last=Instant::now();
                emit("incoming",json!({"id":id,"done":done,"total":total}));
            }
        };
        match receive::receive_tracked(
            &job,
            stream,
            async {
                let _ = stop.await;
            },
            ask,
            progress,
            |key|{contacts::check(&pin,key)?;session_key=Some(key);Ok(())},
        )
        .await
        {
            Ok(Some(paths)) => {
                if let (Some(p),Some(k))=(&from,session_key){self.remember(p,k);}
                let names: Vec<_> = paths
                    .iter()
                    .filter_map(|p| p.file_name())
                    .map(|s| s.to_string_lossy())
                    .collect();
                emit(
                    "stored",
                    json!({"id":id,"folder":self.folder,"names":names}),
                );
            }
            Ok(None) => emit("lost", json!({"id":id,"reason":"cancelled"})),
            Err(e) => {
                if pin.is_some()&&e.kind()==io::ErrorKind::PermissionDenied{
                    eprintln!("known session identity mismatch");
                }
                emit("lost", json!({"id":id,"reason":e.to_string()}));
            },
        }
    }
    fn advert(&self, looking: bool) -> Vec<u8> {
        discovery::advertise(
            self.net.address,
            self.port,
            &self.me.udid(),
            &self.name,
            looking,
        )
    }
}
fn socket(net: Net) -> io::Result<UdpSocket> {
    use socket2::{Domain, Protocol, Socket, Type};
    let s = Socket::new(Domain::IPV4, Type::DGRAM, Some(Protocol::UDP))?;
    s.set_nonblocking(true)?;
    s.set_broadcast(true)?;
    s.set_multicast_if_v4(&net.address)?;
    s.set_multicast_ttl_v4(1)?;
    s.bind(&SocketAddrV4::new(net.address, PORT).into())?;

    UdpSocket::from_std(s.into())
}
struct Link {
    host: Arc<Host>,
    udp: UdpSocket,
    listener: Option<tokio::net::TcpListener>,
}

// One worker and one transfer slot for all interfaces. Keep the receiving
// socket's index alongside every packet, TCP connection and discovered peer.
async fn next_packet(links:&[Link],buf:&mut [u8],start:usize) -> io::Result<(usize,usize,SocketAddr)> {
    use std::task::Poll;
    std::future::poll_fn(|cx| {
        for offset in 0..links.len() {
            let i=(start+offset)%links.len();
            let mut read=tokio::io::ReadBuf::new(buf);
            match links[i].udp.poll_recv_from(cx,&mut read) {
                Poll::Ready(Ok(src))=>return Poll::Ready(Ok((i,read.filled().len(),src))),
                Poll::Ready(Err(e)) if e.kind()==io::ErrorKind::ConnectionReset=>{
                    cx.waker().wake_by_ref();
                }
                Poll::Ready(Err(e))=>return Poll::Ready(Err(e)),
                Poll::Pending=>{}
            }
        }
        Poll::Pending
    }).await
}

async fn next_connection(links:&[Link],start:usize) -> io::Result<(usize,TcpStream,SocketAddr)> {
    use std::task::Poll;
    std::future::poll_fn(|cx| {
        for offset in 0..links.len() {
            let i=(start+offset)%links.len();
            if let Some(listener)=&links[i].listener {
                if let Poll::Ready(result)=listener.poll_accept(cx) {
                    return Poll::Ready(result.map(|(stream,addr)|(i,stream,addr)));
                }
            }
        }
        Poll::Pending
    }).await
}

fn keep_route(previous:Option<&(Peer,Instant,usize)>,route:usize)->bool{
    previous.is_some_and(|(_,last,i)|*i!=route && last.elapsed()<Duration::from_secs(6))
}

// The address comes from the local socket, never from a remote advert. If two
// paths reach the same peer, a switch after confirmation needs a new selection.
fn matches_selection(cmd:&Value,local:Ipv4Addr,links:usize)->bool {
    match cmd.get("local") {
        Some(value)=>value==&local.to_string(),
        None=>links==1, // existing single-interface and loopback clients
    }
}

fn commands() -> mpsc::Receiver<Value> {
    // A dedicated reader can be abandoned on quit; Tokio stdin would block runtime shutdown.
    let (tx, rx) = mpsc::channel(32);
    std::thread::spawn(move || {
        for line in io::stdin().lock().lines().map_while(Result::ok) {
            if let Ok(v) = serde_json::from_str::<Value>(&line) {
                if v["do"] == "quit" || tx.blocking_send(v).is_err() {
                    break;
                }
            }
        }
    });
    rx
}
#[tokio::main(worker_threads = 2)]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    let mut args = std::env::args().skip(1);
    let (mut name, mut folder, mut address, mut prefix) =
        ("nekodrop".to_string(), None, None, 24u8);
    let mut nets=Vec::<Net>::new();
    while let Some(key) = args.next() {
        match key.as_str() {
            "--selftest" => {
                selftest::run().await?;
                println!("{}", json!({"huaweishare_selftest":"passed"}));
                return Ok(());
            }
            "--name" => name = args.next().ok_or("missing name")?,
            "--folder" => folder = args.next().map(PathBuf::from),
            "--link" => {
                let value=args.next().ok_or("missing link")?;
                let (ip,bits)=value.split_once('/').ok_or("missing prefix")?;
                let net=Net{address:ip.parse()?,prefix:bits.parse()?};
                if !net.usable() || nets.iter().any(|n|n.address==net.address) {return Err("invalid link".into());}
                nets.push(net);
            }
            "--address" => {
                address = Some(args.next().ok_or("missing address")?.parse::<Ipv4Addr>()?)
            }
            "--prefix" => prefix = args.next().ok_or("missing prefix")?.parse()?,
            _ => return Err("unexpected argument".into()),
        }
    }
    let name=std::env::var("THOR_LABEL").unwrap_or(name);
    let test=address==Some(Ipv4Addr::LOCALHOST) && prefix==24 && nets.is_empty();
    if test {nets.push(Net{address:Ipv4Addr::LOCALHOST,prefix});}
    if (!test && address.is_some()) || nets.is_empty() || name.trim().is_empty() || name.chars().count()>24 || name.chars().any(char::is_control) {
        return Err("expected active LAN links or loopback".into());
    }
    let folder = folder
        .filter(|p| p.is_absolute())
        .ok_or("absolute receive folder required")?;
    std::fs::create_dir_all(&folder)?;
    let me=if test {Identity::generate()?}else{Identity::load(&std::env::current_exe()?.parent().unwrap().join("../state/device.dpapi"))?};
    let only_send=std::env::var("THOR_ONLY_SEND").as_deref()==Ok("1");
    let me=Arc::new(me);
    let contacts=if test{None}else{Some(Arc::new(contacts::Contacts::load(std::env::current_exe()?.parent().unwrap().join("../state/known.json"))))};
    let mut links=Vec::new();
    let mut turn=0;
    for net in nets {
        let address=net.address;
        let udp=if test {UdpSocket::bind((address,0)).await?}else{
            match socket(net) {Ok(u)=>u,Err(_)=>continue}
        };
        let listener=if only_send {None} else {
            match receive::listen(address).await {Ok(l)=>Some(l),Err(_)=>continue}
        };
        let port=match &listener{Some(l)=>l.local_addr()?.port(),None=>38790};
        let host=Arc::new(Host { me:me.clone(), name:name.clone(), folder:folder.clone(), net, port, contacts:contacts.clone() });
        links.push(Link{host,udp,listener});
    }
    let first=links.first().ok_or("no available network sockets")?;
    let bound:Vec<_>=links.iter().map(|l| l.host.net.address).collect();
    emit("ready",json!({"address":first.host.net.address,"addresses":bound,"port":first.host.port}));
    emit("contacts",json!({"count":contacts.as_ref().map(|v|v.count()).unwrap_or(0)}));
    let mut peers: HashMap<String, (Peer, Instant, usize)> = HashMap::new();
    // Keep incoming identity hints per interface even if the UI shows one destination.
    let mut arrivals:HashMap<(usize,Ipv4Addr),(Peer,Instant)>=HashMap::new();
    let mut active: Option<Active> = None;
    let mut transfers = JoinSet::new();
    let mut commands = commands();
    let mut policy=Policy::new(); let mut reported=Mode::Hidden;
    let mut matched_once=false; let mut looking=false;
    let mut search_end=Instant::now();
    let mut search_id=String::new();
    let mut private_scan=Instant::now();
    let mut timer = interval(Duration::from_secs(4));
    let mut buf = [0; 8193];
    let end=tokio::time::sleep(Duration::from_secs(30));
    tokio::pin!(end);
    let mut replies = HashMap::new();
    loop {
        tokio::select! {
        biased;
        _=&mut end=>break,
        Some(result)=transfers.join_next(), if !transfers.is_empty()=>{
            active=None;
            result?;
        }
        cmd=commands.recv()=>{
            let Some(cmd)=cmd else{break};
            end.as_mut().reset(tokio::time::Instant::now()+Duration::from_secs(30));
            let id=cmd["id"].as_str().unwrap_or_default();
            if cmd["do"]=="pulse"{emit("ack",json!({}));continue;}
            if !matches!(cmd["do"].as_str(),Some("config"|"answer"|"cancel"|"send")){continue;}
            match cmd["do"].as_str().unwrap_or_default(){
                "config"=>{
                    policy.configure(&cmd["values"],only_send);
                    let mode=policy.current();
                    if mode!=reported{matched_once=false;replies.clear();}
                    reported=mode;
                    emit("visibility",json!({"mode":mode.label()}));
                    let scan=cmd["values"]["looking"]==true;
                    if scan&&!looking{search_id=Uuid::new_v4().simple().to_string()[..12].to_ascii_uppercase();}
                    looking=scan;
                    if looking{
                        search_end=Instant::now()+Duration::from_secs(90);
                        if test{
                            if let Some(n)=cmd["values"]["testPort"].as_u64().filter(|n|(38790..=38792).contains(n)){
                                peers.insert("test".to_string(),(Peer{id:"test".into(),host:Ipv4Addr::LOCALHOST,port:n as u16,name:"本机回环".into(),brand:"test",kind:"phone",discovery_id:"".into()},Instant::now(),0));
                            }
                        }
                        for (id,(p,last,route)) in &peers{
                            if last.elapsed()<Duration::from_secs(18){show(id,p,links[*route].host.net.address);}
                        }
                    }
                    timer.reset_immediately();
                }
                "send"=>{
                    let target=cmd["peer"].as_str().unwrap_or_default();
                    if !transfers.is_empty(){emit("tx_end",json!({"id":id,"result":"busy"}));continue;}
                    let Some((p,_,route))=peers.get(target).filter(|(peer,last,route)|
                        looking&&Instant::now()<search_end&&last.elapsed()<Duration::from_secs(20)
                        &&matches!(peer.kind,"phone"|"tablet")&&peer.port>=1024
                        &&cmd["ip"]==peer.host.to_string()&&cmd["port"]==peer.port
                        &&matches_selection(&cmd,links[*route].host.net.address,links.len())
                        &&(if test{peer.host==Ipv4Addr::LOCALHOST}else{links[*route].host.net.admits(peer.host)}))
                    else{emit("tx_end",json!({"id":id,"result":"gone"}));continue;};
                    let peer=p.clone();
                    let host=&links[*route].host;
                    let id=id.to_owned();let (stop,rx)=oneshot::channel();
                    active=Some(Active{admitted:Mode::Hidden,id:id.clone(),stop,answer:None});
                    looking=false;
                    let pin=host.contacts.as_ref().and_then(|c|c.lookup(&peer));
                    transfers.spawn(outgoing::run(host.clone(),peer,id,cmd,rx,pin));
                }
                "answer"=>if let Some(job)=active.as_mut().filter(|a|a.id==id){
                    if let Some(tx)=job.answer.take(){let _=tx.send(cmd["accept"]==true&&job.admitted==policy.current());}
                }
                "cancel"=>if active.as_ref().is_some_and(|a|a.id==id){
                    if let Some(job)=active.take(){let _=job.stop.send(());}
                }
                _=>{}
            }
        }
        _=timer.tick()=>{
            arrivals.retain(|_,(_,t)|t.elapsed()<Duration::from_secs(20));
            peers.retain(|id,(_,last,_)|{
                let fresh=last.elapsed()<Duration::from_secs(20);
                if !fresh && looking{emit("peer_gone",json!({"id":id}));}
                fresh
            });
            replies.clear();
            if looking&&Instant::now()>=search_end{looking=false;emit("scan_end",json!({}));}
            let mode=policy.current();
            if reported!=mode{reported=mode;matched_once=false;emit("visibility",json!({"mode":mode.label()}));}
            let visible=mode==Mode::All;
            // Each socket is bound to one unicast IP. A phone may only answer an
            // active search. Use mode 1 with a short-lived random id; never put
            // the receiver identity or user-selected name in a restricted broadcast.
            let invite=mode==Mode::Known&&contacts.as_ref().is_some_and(|c|c.count()>0);
            if visible||looking||invite {
                let mut sent=false;
                for link in &links {
                    let host=&link.host;
                    let udp=&link.udp;
                    let net=host.net;
                    let address=net.address;
                    let port=host.port;
                    let data=if !visible{
                        if search_id.is_empty()||private_scan.elapsed()>=Duration::from_secs(60){
                            search_id=Uuid::new_v4().simple().to_string()[..12].to_ascii_uppercase();
                            private_scan=Instant::now();
                        }
                        discovery::advertise(address,port,&search_id,"PC",true)
                    }else{host.advert(looking)};
                    let destinations=if test {[Ipv4Addr::LOCALHOST;2]}else{[net.broadcast(), discovery::MULTICAST]};
                    let udp_port=if test {udp.local_addr()?.port()}else{PORT};
                    for dest in destinations {
                        sent |= udp.send_to(&data,(dest,udp_port)).await.is_ok();
                    }
                }
                if !sent {emit("issue",json!({}));}
            }
        }
        incoming=next_connection(&links,turn), if !only_send=>{
            let (route,stream,addr)=incoming?;
            turn=route+1;
            let host=&links[route].host;
            let net=host.net;
            let SocketAddr::V4(addr)=addr else{continue};
            let phone=*addr.ip();
            let mode=policy.current();
            if mode==Mode::Hidden||!transfers.is_empty(){continue;}
            if test {if phone!=Ipv4Addr::LOCALHOST{continue;}}else if bound.contains(&phone)||!net.admits(phone){continue;}
            let from=arrivals.get(&(route,phone)).filter(|(_,t)|t.elapsed()<Duration::from_secs(20)).map(|(p,_)|p.clone());
            let pin=if mode==Mode::Known {
                from.as_ref().and_then(|peer|host.contacts.as_ref()?.lookup(peer))
            }else{None};
            if !mode.permits(pin.is_some()){continue;}
            emit("connection",json!({"ip":phone}));
            let id=format!("hr:{}",Uuid::new_v4().simple());
            let (stop,rx)=oneshot::channel(); let (tx,answer)=oneshot::channel();
            active=Some(Active{admitted:mode,id:id.clone(),stop,answer:Some(tx)});
            let host=host.clone();
            transfers.spawn(async move{host.receive(stream,phone,from,pin,&id,answer,rx).await;});
        }
        packet=next_packet(&links,&mut buf,turn)=>{
            let (route,n,src)=packet?;
            turn=route+1;
            let host=&links[route].host;
            let net=host.net;
            let udp=&links[route].udp;
            let SocketAddr::V4(src)=src else{continue};
            let mode=policy.current();
            if test || (mode==Mode::Hidden&&!looking){continue;}
            let ip=*src.ip(); if bound.contains(&ip) || !net.admits(ip){continue;}
            let Ok(ad)=discovery::parse(&buf[..n],ip,&net) else{continue;};
            let visible=mode.permits(mode==Mode::Known && host.contacts.as_ref().and_then(|c|c.lookup(&ad.peer)).is_some());
            if !visible&&!looking{continue;}
            if let Some(token)=ad.confirm{let _=udp.send_to(&discovery::acknowledge(token),src).await;}
            if visible&&replies.len()<256&&replies.insert((route,ip),()).is_none(){
                if udp.send_to(&host.advert(false),(ip,PORT)).await.is_ok()&&mode==Mode::Known&&!matched_once{
                    matched_once=true;emit("recognized",json!({}));
                }
            }
            if arrivals.len()<256 || arrivals.contains_key(&(route,ip)){
                arrivals.insert((route,ip),(ad.peer.clone(),Instant::now()));
            }
            let id=format!("hw:{}",ad.peer.id);
            // Prefer the first responsive path when Ethernet and Wi-Fi see the same device.
            if keep_route(peers.get(&id),route){continue;}
            if !peers.contains_key(&id)&&peers.len()>=256{continue;}
            if looking&&peers.get(&id).is_none_or(|(old,_,old_route)|old!=&ad.peer||*old_route!=route){
                show(&id,&ad.peer,net.address);
            }
            peers.insert(id,(ad.peer,Instant::now(),route));
        }
        }
    }
    if let Some(job) = active {
        let _ = job.stop.send(());
    }
    let _ = timeout(Duration::from_secs(2), transfers.join_next()).await;
    Ok(())
}
fn show(id: &str, p: &Peer, local:Ipv4Addr) {
    if !matches!(p.kind,"phone"|"tablet")||p.port<1024{return;}
    emit(
        "peer",
        json!({"id":id,"name":p.name,"ip":p.host,"local":local,"port":p.port,"kind":p.kind,"model":format!("{} {}",p.brand,p.kind)}),
    );
}

#[cfg(test)]
mod network_tests {
    use super::*;
    #[test]
    fn sending_uses_the_selected_interface_even_if_the_remote_address_is_unchanged(){
        let cmd=json!({"local":"192.0.2.4"});
        let a=Ipv4Addr::new(192,0,2,4);
        let b=Ipv4Addr::new(192,0,2,5);
        assert!(matches_selection(&cmd,a,3));
        assert!(!matches_selection(&cmd,b,3));
        assert!(!matches_selection(&cmd,b,1));
        assert!(!matches_selection(&json!({}),a,2));
        assert!(!matches_selection(&json!({"local":null}),a,1));
        assert!(matches_selection(&json!({}),a,1));
    }
    #[tokio::test]
    async fn dispatch_preserves_link_for_udp_and_tcp() {
        let local=Ipv4Addr::LOCALHOST;
        let me=Arc::new(Identity::generate().unwrap());
        let mut links=Vec::new();
        for _ in 0..3 {
            let listener=tokio::net::TcpListener::bind((local,0)).await.unwrap();
            let host=Arc::new(Host{me:me.clone(),name:"fixture".into(),folder:PathBuf::new(),
                net:Net{address:local,prefix:24},port:listener.local_addr().unwrap().port(),contacts:None});
            let udp=UdpSocket::bind((local,0)).await.unwrap();
            links.push(Link{host,udp,listener:Some(listener)});
        }
        let remote=UdpSocket::bind((local,0)).await.unwrap();
        let mut buf=[0;64];
        for i in [2,1,0,2,0,1] {
            remote.send_to(b"fixture",links[i].udp.local_addr().unwrap()).await.unwrap();
            let (index,len,addr)=timeout(Duration::from_secs(2),next_packet(&links,&mut buf,0)).await.unwrap().unwrap();
            assert_eq!((index,len,addr),(i,7,remote.local_addr().unwrap()));
            let client=TcpStream::connect((local,links[i].host.port)).await.unwrap();
            let (index,_,addr)=timeout(Duration::from_secs(2),next_connection(&links,0)).await.unwrap().unwrap();
            assert_eq!((index,addr),(i,client.local_addr().unwrap()));
        }
    }
    #[test]
    fn duplicate_discovery_keeps_a_live_route_but_can_fail_over(){
        let phone=Peer{id:"test".into(),host:Ipv4Addr::LOCALHOST,port:38790,name:"phone".into(),brand:"test".into(),kind:"phone",discovery_id:String::new()};
        let mut record=(phone,Instant::now(),0);
        assert!(keep_route(Some(&record),1));
        assert!(!keep_route(Some(&record),0));
        record.1-=Duration::from_secs(7);
        assert!(!keep_route(Some(&record),1));
    }
}
