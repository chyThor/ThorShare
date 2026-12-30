// ThorShare contributors, 2026-12-29 to 2026-12-30. See NOTICE.md for origins and changes.
// SPDX-License-Identifier: GPL-3.0-only
//! From a TCP connection to a shared session key, in both roles, and the
//! messages of the file offer.
use crate::{
    files::Outgoing,
    identity::{encrypt, peer_key, Identity},
    wire::{
        bad, envelope, field, json, open12, open16, open_envelope, parse_json, random, read_frame,
        seal12, seal16, tlv, tlvs, unwrap, write, Frame, Header, Session, MAGIC, PLAIN, RSA,
    },
};
use sha2::{Digest, Sha256};
use base64::{engine::general_purpose::STANDARD, Engine as _};
use serde_json::{json, Value};
use std::{collections::BTreeMap, io, net::Ipv4Addr, time::Duration};
use tokio::{
    io::{AsyncRead, AsyncReadExt},
    net::TcpStream,
};

const STEP: Duration = Duration::from_secs(8);
pub const PACKAGE: &str = "ohos.InterConnection.iShare";
const BUS: &str = "IShareEcologyAuthSession";

/// An object as SoftBus sends it: a C string.
pub fn object(value: Value) -> Vec<u8> {
    let mut out = json(&value);
    out.push(0);
    out
}

fn opening(id: &str) -> Vec<u8> {
    object(json!({
        "CODE": 4, "DEVICE_ID": id, "PEER_NETWORK_ID": id, "PKG_NAME": PACKAGE,
        "SRC_BUS_NAME": BUS, "DST_BUS_NAME": BUS, "REQ_ID": "0",
        "API_VERSION": 2, "MTU_SIZE": 39968, "ROUTE_TYPE": 2,
    }))
}

fn content(frame: &Frame, mode: u8) -> io::Result<&[u8]> {
    let content = open_envelope(&frame.payload)?;
    if frame.header.module != 9 || content.mode != mode {
        return Err(bad("unexpected handshake message"));
    }
    Ok(content.body)
}

/// The sender's half.
pub async fn connect(stream: &mut TcpStream, me: &Identity) -> io::Result<Session> {
    let device_hash = me.device_hash();
    let app = |mode, metadata: &[u8], body: &[u8], sequence| {
        Header::new(9, sequence).pack(&envelope(&device_hash, mode, metadata, body))
    };
    let hello = Header::new(8, 1).pack(&opening(&me.sender_id()));
    write(stream, &hello).await?;
    let opened = read_frame(stream, STEP).await?;
    let accepted = opened.header.module == 8 && opened.header.flags == 1;
    if !accepted || parse_json(&opened.payload)?["CODE"] != 4 {
        return Err(bad("the phone did not open a session"));
    }
    // The kind of computer phones are known to accept.
    let fields: [&[u8]; 4] = [b"1", b"1.0.0", b"15.0", b"AMD64"];
    let fields: Vec<u8> = (1..).zip(fields).flat_map(|(i, v)| tlv(i, v)).collect();
    write(stream, &app(PLAIN, b"", &tlv(2, &fields), 2)).await?;
    let answer = read_frame(stream, STEP).await?;
    let answer = tlvs(content(&answer, PLAIN)?)?;
    let Some(version) = field(&answer, 3) else {
        let says_busy = |v: &[u8]| v.to_ascii_lowercase().windows(4).any(|w| w == b"busy");
        let busy = answer.iter().any(|(_, v)| says_busy(v));
        return Err(bad(if busy {
            "the phone is busy"
        } else {
            "the phone did not answer the capabilities"
        }));
    };
    // The low bit of the version selects the mask function of OAEP.
    let version = field(&tlvs(version)?, 1).unwrap_or_default();
    let sha1 = match std::str::from_utf8(version) {
        Ok("") => false,
        Ok(v) => v.parse::<u32>().map_err(|_| bad("unsupported version"))? & 1 == 1,
        Err(_) => return Err(bad("unsupported version")),
    };

    write(stream, &app(PLAIN, b"", &tlv(6, &tlv(1, &me.public)), 3)).await?;
    let answer = read_frame(stream, Duration::from_secs(15)).await?;
    let der=unwrap(unwrap(content(&answer, PLAIN)?,6)?,2)?;
    let peer=peer_key(der)?;
    let remote_key=Sha256::digest(der).into();
    let (nonce, key) = (random::<16>(), random::<32>());
    let challenge = tlv(6, &tlv(3, &[&nonce[..], &key].concat()));
    let sealed = encrypt(&peer, &challenge, sha1)?;
    write(stream, &app(RSA, &tlv(1, &random::<8>()), &sealed, 4)).await?;
    let answer = read_frame(stream, STEP).await?;
    let answer = me.decrypt(content(&answer, RSA)?, sha1)?;
    let key = open16(&key, &nonce, unwrap(unwrap(&answer, 6)?, 4)?)?;
    let key = key.try_into();
    let key = key.map_err(|_| bad("unexpected session key size"))?;
    Ok(Session { device_hash, key, remote_key })
}

#[derive(Debug)]
pub struct Offer {
    pub desktop_sender: bool,
    pub count: usize,
    pub total: u64,
}

/// The receiver's half, up to the offer.
pub async fn accept(stream: &mut TcpStream, me: &Identity) -> io::Result<(Session, Offer)> {
    let device_hash = me.device_hash();
    let app = |mode, metadata: &[u8], body: &[u8]| {
        Header::new(9, 0).pack(&envelope(&device_hash, mode, metadata, body))
    };
    let opened = read_frame(stream, Duration::from_secs(4)).await?;
    let request = parse_json(&opened.payload)?;
    if opened.header.module != 8 || request["CODE"] != 4 || request["DST_BUS_NAME"] != BUS {
        return Err(bad("unsupported session"));
    }
    let mut header = Header::new(8, 0);
    header.flags = 1;
    // Lower case, as Huawei's own software answers.
    let hello = header.pack(&opening(&me.udid().to_lowercase()));
    write(stream, &hello).await?;
    let request = read_frame(stream, STEP).await?;
    let caps = unwrap(content(&request, PLAIN)?, 2)?;
    // Desktop senders may wait for our MetaNode after LAN confirmation.
    // Only use this hint for ordering, not to authenticate the peer.
    let desktop_sender = tlvs(caps).is_ok_and(|fields| {
        field(&fields, 2) == Some(b"1.0.0")
            && matches!(
                field(&fields, 4),
                Some(b"AMD64" | b"x86_64" | b"arm64" | b"ARM64")
            )
    });
    write(stream, &app(PLAIN, b"", &tlv(3, &tlv(1, b"")))).await?;
    let request = read_frame(stream, STEP).await?;
    let der=unwrap(unwrap(content(&request, PLAIN)?,6)?,1)?;
    let peer=peer_key(der)?;
    let remote_key=Sha256::digest(der).into();
    write(stream, &app(PLAIN, b"", &tlv(6, &tlv(2, &me.public)))).await?;

    let request = read_frame(stream, STEP).await?;
    let challenge = me.decrypt(content(&request, RSA)?, false)?;
    let challenge = unwrap(unwrap(&challenge, 6)?, 3)?;
    let (nonce, key) = challenge
        .split_first_chunk::<16>()
        .and_then(|(n, k)| Some((n, k.try_into().ok()?)))
        .ok_or_else(|| bad("invalid challenge"))?;
    let session = Session {
        remote_key,
        device_hash,
        key: random(),
    };
    let sealed = tlv(6, &tlv(4, &seal16(key, nonce, &session.key)));
    let sealed = encrypt(&peer, &sealed, false)?;
    write(stream, &app(RSA, &tlv(1, &random::<8>()), &sealed)).await?;

    let request = read_frame(stream, STEP).await?;
    let offer = session.open_message(&request.payload)?;
    let fields = tlvs(unwrap(&offer, 7)?)?;
    let number = |tag| {
        let text = std::str::from_utf8(field(&fields, tag)?).ok()?;
        text.parse::<u64>().ok()
    };
    let (count, total) = number(3)
        .zip(number(4))
        .ok_or_else(|| bad("invalid offer"))?;
    let count = usize::try_from(count).unwrap_or(0);
    if !(1..=crate::dfile::MAX_FILES).contains(&count) {
        return Err(bad("unsupported number of files"));
    }
    Ok((
        session,
        Offer {
            count,
            total,
            desktop_sender,
        },
    ))
}

// ---- messages ----

// The same table is embedded in the Windows file picker. UI categories describe
// suffixes only. The mobile endpoint has two tested families, not a distinct
// protocol for each UI category.
fn extension(name: &str) -> String {
    match name.rsplit_once('.') {
        Some((stem, ext)) if !stem.is_empty()=>ext.to_ascii_lowercase(),
        _=>String::new(),
    }
}
fn category(ext:&str)->&'static str {
    for row in include_str!("../../../../categories.txt").lines(){
        let mut words=row.split_whitespace();
        let Some(title)=words.next() else{continue};
        if words.any(|e|e==ext){return title;}
    }
    "文件"
}
fn gallery(files:&[Outgoing])->bool{
    !files.is_empty()&&files.iter().all(|f|matches!(category(&extension(&f.name)),"图片"|"视频"))
}

/// Gallery (0) and documents (3) on HarmonyOS. Field 7 counts extensions; the names
/// come later.
pub fn offer(files: &[Outgoing], name: &str) -> Vec<u8> {
    let mut types = BTreeMap::<String, usize>::new();
    for file in files {
        *types.entry(extension(&file.name)).or_default() += 1;
    }
    let photos = gallery(files);
    let total: u64 = files.iter().map(|f| f.size).sum();
    let count = files.len().to_string();
    let fields = [
        (1, if photos { "0" } else { "3" }.into()),
        (2, name.as_bytes().to_vec()),
        (3, count.clone().into()),
        (4, total.to_string().into()),
        (5, b"0".to_vec()),
        (6, count.into()),
        (7, json(&json!(types))),
        (16, b"0".to_vec()),
    ];
    let fields = fields.iter().flat_map(|(tag, value)| tlv(*tag, value));
    tlv(7, &fields.collect::<Vec<u8>>())
}

// Keep the file unchanged. Gallery importers expect epoch milliseconds and a
// matching UTC date string, not an unspecified -1 timestamp.
fn stamp(ms: u64) -> String {
    use windows_sys::Win32::{Foundation::{FILETIME,SYSTEMTIME}, System::Time::FileTimeToSystemTime};
    let ticks=(ms+11644473600000)*10000;
    let ft=FILETIME{dwLowDateTime:ticks as u32,dwHighDateTime:(ticks>>32) as u32};
    let mut dt=std::mem::MaybeUninit::<SYSTEMTIME>::uninit();
    // SAFETY: both pointers refer to live structures. Read only on success.
    if unsafe{FileTimeToSystemTime(&ft,dt.as_mut_ptr())}==0{return String::new();}
    let d=unsafe{dt.assume_init()};
    format!("{:04}-{:02}-{:02} {:02}:{:02}:{:02}",d.wYear,d.wMonth,d.wDay,d.wHour,d.wMinute,d.wSecond)
}
pub fn preview(files: &[Outgoing]) -> Vec<u8> {
    let names: Vec<_> = files.iter().map(|f| f.name.as_str()).collect();
    let gallery=gallery(files);
    let millis:Vec<i64>=files.iter().map(|f|{
        if !gallery{return -1;}
        use std::time::{SystemTime,UNIX_EPOCH};
        let now=SystemTime::now();
        let modified=f.path.metadata().and_then(|m|m.modified()).unwrap_or(now);
        let dt=if modified<=UNIX_EPOCH || modified>now {now}else{modified};
        dt.duration_since(UNIX_EPOCH).unwrap_or_default().as_millis() as i64
    }).collect();
    let times:Vec<_>=millis.iter().map(|&ms|if ms<0 {String::new()}else{stamp(ms as u64)}).collect();
    let dates = json!({"date_added": millis, "date_taken": millis, "detail_time": times});
    let mut body = tlv(11, names.join("|").as_bytes());
    body.extend(tlv(13, &json(&dates)));
    tlv(8, &body)
}

/// A one-word control such as `user_confirm`.
pub fn word(tag: usize, text: &str) -> Vec<u8> {
    tlv(1, &tlv(tag, text.as_bytes()))
}

/// True when the other side gave up or said no.
pub fn refused(body: &[u8]) -> bool {
    const WORDS: [&[u8]; 3] = [b"user_reject", b"receiverCancel", b"senderCancel"];
    let commands = tlvs(body).unwrap_or_default();
    commands
        .iter()
        .filter(|f| f.0 == 1)
        .flat_map(|f| tlvs(f.1).unwrap_or_default())
        .any(|(_, value)| WORDS.contains(&value))
}

pub fn logical(address: Ipv4Addr) -> Vec<u8> {
    tlv(10, &tlv(1, address.to_string().as_bytes()))
}

pub const META_INFO: u32 = 0xFFFF_0002;
pub const META_ACK: u32 = 0xFFFF_0008;
pub const META_ACK_TEXT: &[u8] = b"META_DEVICE_INFO_ACK\0";
pub const CHANNEL: u32 = 0xFFFF_0004;

pub fn meta(name: &str, node_id: &str) -> Value {
    json!({"DEVICE_NAME": name, "DEVICE_TYPE_ID": 12, "META_NODE_ID": node_id, "FLAG": 100})
}

pub fn verify_lan(address: Ipv4Addr, port: u16) -> Vec<u8> {
    let address = address.to_string();
    object(json!({"CODE": 3, "P2P_IP": address, "P2P_PORT": port, "PROTOCOL_TYPE": 4}))
}

pub fn port(value: &Value) -> io::Result<u16> {
    let port = value["P2P_PORT"].as_u64();
    port.and_then(|p| u16::try_from(p).ok())
        .filter(|p| *p != 0)
        .ok_or_else(|| bad("invalid channel port"))
}

pub fn channel_key(value: &Value) -> io::Result<[u8; 32]> {
    let key = value["SESSION_KEY"].as_str();
    key.and_then(|k| STANDARD.decode(k).ok()?.try_into().ok())
        .ok_or_else(|| bad("invalid channel key"))
}

/// The byte channel has a shorter frame header than everything else.
pub fn bytes_frame(key: &[u8; 32], plain: &[u8]) -> Vec<u8> {
    let mut nonce = random::<12>();
    nonce[..4].fill(0); // the sequence number
    let sealed = seal12(key, nonce, plain);
    let mut out = MAGIC.to_le_bytes().to_vec();
    out.extend([0; 8]);
    out.extend((sealed.len() as u32).to_le_bytes());
    out.extend(sealed);
    out
}

/// Two photo thumbnails already exceed 64 KiB.
pub const PREVIEW_MTU: u64 = 64 << 20;

pub async fn read_bytes<R>(stream: &mut R, key: &[u8; 32]) -> io::Result<Vec<u8>>
where
    R: AsyncRead + Unpin,
{
    let mut head = [0; 16];
    stream.read_exact(&mut head).await?;
    let word = |at: usize| u32::from_le_bytes([head[at], head[at + 1], head[at + 2], head[at + 3]]);
    let size = u64::from(word(12));
    if word(0) != MAGIC || word(8) != 0 || size > PREVIEW_MTU + 28 {
        return Err(bad("invalid byte channel frame"));
    }
    let mut sealed = Vec::new();
    if stream.take(size).read_to_end(&mut sealed).await? as u64 != size {
        return Err(io::ErrorKind::UnexpectedEof.into());
    }
    open12(key, &sealed)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn gallery_preview_preserves_names_and_modified_time() {
        assert_eq!(stamp(1704067200000),"2024-01-01 00:00:00");
        let dir=tempfile::tempdir().unwrap();
        let path=dir.path().join("中文.JPG");
        std::fs::write(&path,b"test").unwrap();
        let items=crate::files::outgoing(&[path]).unwrap();
        let payload=preview(&items);
        let fields=tlvs(unwrap(&payload,8).unwrap()).unwrap();
        assert_eq!(field(&fields,11).unwrap(),"中文.JPG".as_bytes());
        let info=parse_json(field(&fields,13).unwrap()).unwrap();
        let ms=info["date_added"][0].as_u64().unwrap();
        assert!(ms>1600000000000);
        assert_eq!(info["date_taken"][0],ms);
        assert_eq!(info["detail_time"][0],stamp(ms));
    }

    #[test]
    fn offers_count_extensions_and_keep_photos_apart() {
        let offer = |names: &[&str]| {
            let file = |name: &&str| Outgoing {
                path: Default::default(),
                name: name.to_string(),
                size: 5,
            };
            let files: Vec<_> = names.iter().map(file).collect();
            let body = offer(&files, "PC");
            let fields = tlvs(unwrap(&body, 7).unwrap()).unwrap();
            let text = |tag| String::from_utf8_lossy(field(&fields, tag).unwrap()).into_owned();
            [text(1), text(3), text(4), text(7)]
        };
        let photos = offer(&["a.JPG", "b.png"]);
        assert_eq!(photos, ["0", "2", "10", r#"{"jpg":1,"png":1}"#]);
        let mixed = offer(&["a.jpg", "Makefile", "b.mp4"]);
        assert_eq!(mixed, ["3", "3", "15", r#"{"":1,"jpg":1,"mp4":1}"#]);
        assert_eq!(offer(&["片段.Mp4","相片.heic"])[0],"0");
        for (sample,kind) in [("试验.pdf","文档"),("音乐.wav","音频"),("a.tar.GZ","压缩包"),
            ("demo.hap","安装包"),("demo.APK","安装包"),("test.jpg.exe","程序"),(".jpg","文件"),("w.zzz","文件")] {
            assert_eq!(category(&extension(sample)),kind);
            assert_eq!(offer(&[sample])[0],"3");
            assert_eq!(offer(&["a.jpg",sample])[0],"3");
        }
        assert!(refused(&word(1, "user_reject")));
        assert!(!refused(&word(1, "user_confirm")));
    }
}
