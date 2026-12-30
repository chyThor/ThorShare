// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
// Discovery is a hint. Only a completed, manually approved transfer can add
// an entry. The response is still gated on the peer key during the next session.
use std::{collections::BTreeMap,io,path::{Path,PathBuf},sync::Mutex};
use nekodrop_huaweishare::discovery::Peer;
type Entries=BTreeMap<String,String>;
pub struct Contacts{path:PathBuf,entries:Mutex<Entries>}
impl Contacts {
    pub fn load(path:PathBuf)->Self{
        let entries=Self::read(&path).unwrap_or_default();
        Self{path,entries:Mutex::new(entries)}
    }
    fn read(path:&Path)->Option<Entries>{
        if !path.is_file()||path.metadata().ok()?.len()>65536{return None}
        let list:Entries=serde_json::from_slice(&std::fs::read(path).ok()?).ok()?;
        let valid=|s:&str|s.len()==64&&s.bytes().all(|b|b.is_ascii_hexdigit());
        (list.len()<=128&&list.iter().all(|(k,v)|valid(k)&&valid(v))).then_some(list)
    }
    pub fn lookup(&self,p:&Peer)->Option<String>{
        self.entries.lock().ok()?.get(&p.discovery_id).cloned()
    }
    pub fn count(&self)->usize{self.entries.lock().map(|v|v.len()).unwrap_or(0)}
    pub fn remember(&self,p:&Peer,key:[u8;32])->io::Result<()>{
        let mut table=self.entries.lock().map_err(|_|io::Error::other("lock"))?;
        let v=hex::encode(key);
        if table.get(&p.discovery_id)==Some(&v){return Ok(())}
        if table.len()>=128&&!table.contains_key(&p.discovery_id){return Err(io::Error::other("contact limit"));}
        let mut next=table.clone();
        next.insert(p.discovery_id.clone(),v);
        let mut file=tempfile::NamedTempFile::new_in(self.path.parent().unwrap())?;
        serde_json::to_writer(file.as_file_mut(),&next)?;
        file.as_file_mut().sync_all()?;
        file.persist(&self.path).map_err(|e|e.error)?;
        *table=next;
        Ok(())
    }
}
pub fn check(expected:&Option<String>,key:[u8;32])->io::Result<()>{
    if expected.as_ref().is_some_and(|v|*v!=hex::encode(key)){
        return Err(io::Error::new(io::ErrorKind::PermissionDenied,"device changed"))
    }
    Ok(())
}
#[cfg(test)]
mod tests{
 use super::*;
 #[test]fn remembers_only_per_device_and_checks_session(){
    let tmp=tempfile::tempdir().unwrap();let path=tmp.path().join("known.json");
    let list=Contacts::load(path.clone());
    let mut p=Peer{id:"local".into(),host:"127.0.0.1".parse().unwrap(),port:38791,name:"a".into(),brand:"test",kind:"phone",discovery_id:"a".repeat(64)};
    assert!(list.lookup(&p).is_none());list.remember(&p,[1;32]).unwrap();
    let reloaded=Contacts::load(path.clone());p.host="127.0.0.2".parse().unwrap();
    let pin=reloaded.lookup(&p);assert!(pin.is_some());assert!(check(&pin,[1;32]).is_ok());assert!(check(&pin,[2;32]).is_err());
    p.discovery_id="b".repeat(64);assert!(reloaded.lookup(&p).is_none());
    std::fs::write(&path,b"not json").unwrap();assert_eq!(Contacts::load(path).count(),0);
 }
}
