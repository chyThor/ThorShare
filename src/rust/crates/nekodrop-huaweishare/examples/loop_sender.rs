// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
use nekodrop_huaweishare::{files,identity::Identity,send};
use std::{future::pending,net::{Ipv4Addr,SocketAddrV4},path::PathBuf};
#[tokio::main(worker_threads=1)]
async fn main()->std::io::Result<()>{
 let paths:Vec<PathBuf>=std::env::args().skip(1).map(PathBuf::from).collect();
 let items=files::outgoing(&paths)?;
 let me=Identity::generate()?;
 let local=Ipv4Addr::LOCALHOST;
 let job=send::Job{me:&me,name:"本机测试",local,to:SocketAddrV4::new(local,38790),files:&items};
 println!("{:?}",send::send(&job,pending(),|_|{}).await?);
 Ok(())
}
