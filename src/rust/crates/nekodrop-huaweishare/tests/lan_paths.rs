// SPDX-License-Identifier: GPL-3.0-only
//! Independent sockets at one port, all confined to IPv4 loopback. They model
//! the three PC attachments, not the radio, firewall or phone OS.
use nekodrop_huaweishare::{files, identity::Identity, receive, send};
use std::{
    future::pending,
    io,
    net::{IpAddr, Ipv4Addr, SocketAddrV4},
    time::Duration,
};
use tokio::{
    net::{TcpListener, UdpSocket},
    time::timeout,
};

#[tokio::test]
async fn three_local_paths_keep_the_selected_source_in_both_directions() -> io::Result<()> {
    let root = tempfile::tempdir()?;
    let pc = Identity::generate()?;
    let phone = Identity::generate()?;
    let ips = [1, 2, 3, 4].map(|last| Ipv4Addr::new(127, 0, 0, last));
    let mut tcp = Vec::new();
    let mut udp = Vec::new();
    let (mut t, mut u) = (0, 0);
    for ip in ips {
        assert!(ip.is_loopback());
        let listener = TcpListener::bind((ip, t)).await?;
        let socket = UdpSocket::bind((ip, u)).await?;
        t = listener.local_addr()?.port();
        u = socket.local_addr()?.port();
        tcp.push(listener);
        udp.push(socket);
    }
    let source = root.path().join("sample.bin");
    for (from, to) in [(0,3), (3,0), (1,3), (3,1), (2,3), (3,2)] {
        let tag = [from as u8, to as u8];
        let mut buf = [0; 3];
        udp[from].send_to(&tag, (ips[to], u)).await?;
        let (length, peer) = timeout(Duration::from_secs(2), udp[to].recv_from(&mut buf)).await??;
        assert_eq!(&buf[..length], &tag);
        assert_eq!(peer, SocketAddrV4::new(ips[from], u).into());

        let data = tag.repeat(4097);
        std::fs::write(&source, &data)?;
        let items = files::outgoing(std::slice::from_ref(&source))?;
        let dst = root.path().join(format!("in-{from}-{to}"));
        std::fs::create_dir(&dst)?;
        let tx = send::Job {
            me: if from == 3 { &phone } else { &pc },
            name: "Sender",
            local: ips[from],
            to: SocketAddrV4::new(ips[to], t),
            files: &items,
        };
        let rx = receive::Job {
            me: if to == 3 { &phone } else { &pc },
            name: "Receiver",
            local: ips[to],
            phone: ips[from],
            folder: &dst,
        };
        let receive_one = async {
            let (stream, addr) = tcp[to].accept().await?;
            assert_eq!(addr.ip(), IpAddr::V4(ips[from]));
            assert_eq!(stream.local_addr()?.ip(), IpAddr::V4(ips[to]));
            let expected = data.len() as u64;
            receive::receive(
                &rx, stream, pending(),
                |count, bytes| async move { count == 1 && bytes == expected },
                |_, _| {},
            ).await
        };
        let (sent, stored) = timeout(Duration::from_secs(12), async {
            tokio::join!(send::send(&tx, pending(), |_| {}), receive_one)
        }).await?;
        assert_eq!(sent?, send::Sent::Delivered);
        assert_eq!(stored?.unwrap().len(), 1);
        assert_eq!(std::fs::read(dst.join("sample.bin"))?, data);
    }
    Ok(())
}
