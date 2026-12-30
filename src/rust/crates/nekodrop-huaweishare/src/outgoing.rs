// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
use super::*;
use nekodrop_huaweishare::{files,send};
use std::os::windows::fs::MetadataExt;

fn checked_paths(cmd:&Value)->io::Result<Vec<files::Outgoing>>{
    let error=||io::Error::other("invalid selection");
    let raw=cmd["paths"].as_array().filter(|v|(1..=100).contains(&v.len())).ok_or_else(error)?;
    let mut paths=Vec::new();
    for item in raw{
        let s=item.as_str().ok_or_else(error)?;
        let p=PathBuf::from(s);
        if !p.is_absolute()||s.get(1..3)!=Some(":\\")||s[3..].contains(':')||s.split('\\').any(|v|matches!(v,"."|"..")){return Err(error())}
        for ancestor in p.ancestors(){
            if ancestor.symlink_metadata()?.file_attributes()&0x400!=0{return Err(error())}
        }
        paths.push(p);
    }
    let files=files::outgoing(&paths)?;
    let size=files.iter().try_fold(0u64,|n,f|n.checked_add(f.size)).ok_or_else(error)?;
    if size>2_147_483_648||cmd["total"].as_u64()!=Some(size){return Err(error())}
    Ok(files)
}

pub async fn run(host:Arc<Host>,peer:Peer,id:String,cmd:Value,stop:oneshot::Receiver<()>,pin:Option<String>){
    let files=match checked_paths(&cmd){Ok(v)=>v,Err(_)=>{emit("tx_end",json!({"id":id,"result":"invalid"}));return;}};
    let job=send::Job{me:&host.me,name:&host.name,local:host.net.address,to:SocketAddrV4::new(peer.host,peer.port),files:&files};
    let mut key=None;let mut last=Instant::now()-Duration::from_secs(1);
    let size=cmd["total"].as_u64().unwrap();
    let progress=|done|if done==size||last.elapsed()>=Duration::from_millis(100){
        last=Instant::now();emit("outgoing",json!({"id":id,"done":done}));
    };
    let result=send::send_tracked(&job,async{let _=stop.await;},progress,|k|{
        contacts::check(&pin,k)?;key=Some(k);
        emit("tx_offer",json!({"id":id}));Ok(())
    }).await;
    let label=match result{
        Ok(send::Sent::Delivered)=>{
            if let Some(k)=key{host.remember(&peer,k);}
            "delivered"
        },
        Ok(send::Sent::Declined)=>"declined",
        Ok(send::Sent::Cancelled)=>"cancelled",
        Err(e)=>{
            eprintln!("tx failed: {e}");
            match e.kind(){io::ErrorKind::TimedOut=>"timeout",io::ErrorKind::PermissionDenied=>"identity",_=>"failed"}
        }
    };
    emit("tx_end",json!({"id":id,"result":label}));
}
