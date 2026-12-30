// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
use serde_json::Value;
use std::time::{Instant,Duration,SystemTime};

#[derive(Clone,Copy,Debug,PartialEq,Eq)]
pub enum Mode { Hidden, Known, All }
impl Mode {
    pub fn permits(self, matched:bool)->bool {
        self==Mode::All || (self==Mode::Known && matched)
    }
    pub fn label(self)->&'static str {
        match self { Mode::All=>"all", Mode::Known=>"known", Mode::Hidden=>"hidden" }
    }
}
pub struct Policy { mode:Mode, until:Instant, wall:SystemTime }
impl Policy {
    pub fn new()->Self{
        Self{mode:Mode::Hidden,until:Instant::now(),wall:SystemTime::now()}
    }
    pub fn configure(&mut self,v:&Value,send_only:bool) {
        self.mode=Mode::Hidden;
        if send_only || v["discoverable"]!=true {return;}
        match v["mode"].as_str(){
            Some("known")=>self.mode=Mode::Known,
            Some("all")=>{
                let Some(ms)=v["ttlMs"].as_u64().filter(|n|(1..=600000).contains(n)) else{return};
                let delay=Duration::from_millis(ms);
                self.until=Instant::now()+delay;
                self.wall=SystemTime::now()+delay;
                self.mode=Mode::All;
            }
            _=>{}
        }
    }
    pub fn current(&mut self)->Mode{
        if self.mode==Mode::All&&(Instant::now()>=self.until||SystemTime::now()>=self.wall){
            self.mode=Mode::Known;
        }
        self.mode
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;
    #[test]fn restricted_mode_and_timeout(){
        let mut p=Policy::new();
        assert!(!p.current().permits(true));
        for ms in [0,600001,-1]{
            p.configure(&json!({"mode":"all","discoverable":true,"ttlMs":ms}),false);
            assert_eq!(p.current(),Mode::Hidden);
        }
        let all=json!({"mode":"all","discoverable":true,"ttlMs":600000});
        p.configure(&all,true);assert_eq!(p.current(),Mode::Hidden);
        p.configure(&all,false);assert!(p.current().permits(false));
        p.wall=SystemTime::now();assert_eq!(p.current(),Mode::Known);
        p.configure(&all,false);p.until=Instant::now();
        assert!(!p.current().permits(false));assert!(p.current().permits(true));
        p.configure(&json!({"mode":"known","discoverable":true}),false);
        assert_eq!(p.current(),Mode::Known);
        p.configure(&json!({"mode":"oops","discoverable":true}),false);
        assert!(!p.current().permits(true));
    }
}
