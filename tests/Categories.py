"""Staged binaries only. Loopback. No packages or applications are installed or run."""
from duplex import *
from pathlib import Path

def send(src, dst, paths, name):
    src.cfg(False, True, dst.port)
    p=src.wait('peer')
    src.write('send',peer=p['id'],ip=p['ip'],port=p['port'],paths=[str(f) for f in paths],
              id=name,total=sum(f.stat().st_size for f in paths))

def checks(root):
    sender=Endpoint(root/'out',True)
    target=Endpoint(root/'in')
    try:
        assert target.wait('visibility')['mode']=='all'
        for i,group in enumerate([['华为分享.png'],['Video.MP4'],['1.jpg','clip.mov'],['notes.pdf','text.txt'],
                                  ['music.flac'],['a.7z','压缩.zip'],['empty.hap','empty.apk','empty.msi'],
                                  ['photo.jpg','doc.docx','bundle.app'],['README','x.unknown']]):
            files=[]
            for item in group:
                f=root/item
                # Synthetic payloads test classification and transport, not format decoding.
                f.write_bytes((b'Thor offline transport fixture '+item.encode('utf8'))*100)
                files.append(f)
            send(sender,target,files,str(i))
            req=target.wait('asked')
            assert len(req['files'])==len(files)
            target.write('answer',id=req['id'],accept=True)
            assert sender.wait('tx_end')['result']=='delivered'
            got=target.wait('stored')['names']
            assert set(got)==set(group)
            for f in files:
                assert hashlib.sha256((target.dir/f.name).read_bytes()).digest()==hashlib.sha256(f.read_bytes()).digest()
            print('PASS loopback names + bytes',i,len(files),flush=True)
        target.cfg(True,mode='all',ttlMs=250)
        assert target.wait('visibility')['mode']=='all'
        time.sleep(.36)
        send(sender,target,files,'expiry')
        assert sender.wait('tx_end')['result']=='failed'
        assert target.wait('visibility')['mode']=='known'
        print('PASS unrecognized sender refused after expiration',flush=True)
        target.cfg(True,mode='known')
        assert target.wait('visibility')['mode']=='known'
        send(sender,target,files,'unknown')
        assert sender.wait('tx_end')['result']=='failed'
        print('PASS unrecognized sender refused in known mode',flush=True)
        target.cfg(True,mode='all',ttlMs=600000)
        assert target.wait('visibility')['mode']=='all'
        send(sender,target,files,'pending')
        req=target.wait('asked')
        target.cfg(True,mode='known')
        assert target.wait('visibility')['mode']=='known'
        target.write('answer',id=req['id'],accept=True)
        assert sender.wait('tx_end')['result']=='declined'
        assert target.wait('lost')
        print('PASS pending offer cannot cross a change to known mode')
    finally:
        sender.close()
        target.close()
if __name__=='__main__':
    with tempfile.TemporaryDirectory(dir=base/'tests') as tmp:checks(Path(tmp))
