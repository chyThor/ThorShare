"""Offscreen end-to-end test. Both workers bind only IPv4 loopback."""
from pathlib import Path
import queue, threading, json, subprocess, hashlib, tempfile, os, time
base=Path(__file__).resolve().parents[1]
exe=base/'staging/ThorReceiver.exe'
class Endpoint:
    def __init__(self,folder,tx=False):
        self.events=queue.Queue()
        self.dir=folder
        self.p=subprocess.Popen([exe,'--folder',folder,'--name','Thor','--address','127.0.0.1','--prefix','24'],env=dict(os.environ,THOR_ONLY_SEND=str(int(tx))),stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True,encoding='utf8',creationflags=subprocess.CREATE_NO_WINDOW)
        threading.Thread(target=self.read,daemon=True).start()
        self.port=self.wait('ready')['port']
        self.cfg(not tx)
    def read(self):
        for l in self.p.stdout:self.events.put(json.loads(l))
    def write(self,action,**fields):
        self.p.stdin.write(json.dumps(dict(fields,do=action))+'\n')
        self.p.stdin.flush()
    def cfg(self,visible,scan=False,port=0,**opts):
        self.write('config',values=dict(dict(discoverable=visible,mode="all" if visible else "hidden",ttlMs=600000,looking=scan,testPort=port),**opts))
    def wait(self,event):
        until=time.monotonic()+15
        while True:
            item=self.events.get(timeout=max(.01,until-time.monotonic()))
            if item['event']==event:return item
            if item['event'] in ('tx_end','lost','issue'):raise RuntimeError(item)
    def close(self):
        self.p.stdin.close()
        try:self.p.wait(4)
        except subprocess.TimeoutExpired:self.p.kill();raise
        assert self.p.returncode==0
def run(d):
    f=d/'华为分享测试.png';f.write_bytes((base/'previews/ShareIcons.png').read_bytes())
    tx=Endpoint(d/'tx',True)
    rx=Endpoint(d/'rx')
    try:
        for mode in ['changed','reject','cancel','accept','accept']:
            tx.cfg(False,True,rx.port)
            peer=tx.wait('peer')
            assert peer['ip']=='127.0.0.1' and peer['port']==rx.port
            tx.write('send',peer=peer['id'],ip=peer['ip'],port=peer['port']+int(mode=='changed'),id=mode,paths=[str(f)],total=f.stat().st_size)
            if mode=='changed':
                assert tx.wait('tx_end')['result']=='gone'
            else:
                tx.wait('tx_offer')
                req=rx.wait('asked')
                assert req['total']==f.stat().st_size
                if mode=='cancel':tx.write('cancel',id=mode)
                else:rx.write('answer',id=req['id'],accept=mode=='accept')
                result=tx.wait('tx_end')
                assert result['result']==dict(reject='declined',accept='delivered',cancel='cancelled')[mode],result
                if mode=='accept':
                    name=rx.wait('stored')['names'][0]
                    assert (rx.dir/name).read_bytes()==f.read_bytes()
                else:rx.wait('lost')
            print('PASS',mode,flush=True)
        assert len(list(rx.dir.glob('*')))==2
        print('PASS same file twice',f.stat().st_size,hashlib.sha256(f.read_bytes()).hexdigest())
    finally:
        tx.close();rx.close()
if __name__=='__main__':
    with tempfile.TemporaryDirectory(dir=base/'tests') as tmp:run(Path(tmp))
