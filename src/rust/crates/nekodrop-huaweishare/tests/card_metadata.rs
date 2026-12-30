// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
//! Check what reaches a phone before consent. This does not predict its UI.
use nekodrop_huaweishare::{
    files::Outgoing,
    handshake::{offer, preview},
    wire::{field, parse_json, tlvs, unwrap},
};
use serde_json::{json, Value};

fn message(names: &[&str], device: &str) -> (Vec<u8>, Vec<u8>) {
    let files: Vec<_> = names.iter().map(|name| Outgoing {
        name: name.to_string(), size: 1447, path: Default::default(),
    }).collect();
    (offer(&files, device), preview(&files))
}

fn check(names: &[&str], class: &[u8], summary: Value) {
    for device in ["Thor", "工作站 甲"] {
        let (before, after) = message(names, device);
        let fields = tlvs(unwrap(&before, 7).unwrap()).unwrap();
        assert_eq!(field(&fields, 1), Some(class));
        assert_eq!(field(&fields, 2), Some(device.as_bytes()));
        assert_eq!(field(&fields, 3).unwrap(), names.len().to_string().as_bytes());
        assert_eq!(field(&fields, 4).unwrap(), (1447 * names.len()).to_string().as_bytes());
        assert_eq!(parse_json(field(&fields, 7).unwrap()).unwrap(), summary);
        assert!(field(&fields, 11).is_none());
        let details = tlvs(unwrap(&after, 8).unwrap()).unwrap();
        assert_eq!(field(&details, 11).unwrap(), names.join("|").as_bytes());
    }
}

#[test]
fn sender_name_is_independent_of_file_type() {
    check(&["报告.PDF"], b"3", json!({"pdf":1}));
    check(&["图.jpg"], b"0", json!({"jpg":1}));
    check(&["photo.jpg.pdf", "test.Pdf"], b"3", json!({"pdf":2}));
    check(&["x.JPG", "doc.pdf"], b"3", json!({"jpg":1,"pdf":1}));
    check(&["photo.pdf.exe"], b"3", json!({"exe":1}));
    check(&["a.hap", "b.APK"], b"3", json!({"hap":1,"apk":1}));
}

#[test]
fn extensionless_files_do_not_claim_a_type_or_leak_names() {
    for plain in ["README", ".pdf", "无后缀", "image."] {
        check(&[plain], b"3", json!({"":1}));
        assert_eq!(message(&[plain], "Thor").0, message(&["Sun"], "Thor").0);
    }
    check(&["Photo.JPG", "Document"], b"3", json!({"jpg":1,"":1}));
    check(&["Movie.MP4", "Photo.JPEG"], b"0", json!({"mp4":1,"jpeg":1}));
}

#[test]
fn same_batch_size_and_family_do_not_hide_extension_counts() {
    let a = message(&["a.PDF","b.PDF","c.mp3","d.mp3"], "Thor");
    let b = message(&["x.mp3","y.pdf","z.pdf","t.MP3"], "Thor");
    assert_eq!(a.0, b.0);
    assert_ne!(a.1, b.1);
    check(&["a.PDF","b.PDF","c.mp3","d.mp3"], b"3", json!({"pdf":2,"mp3":2}));
    check(&["a.jpg","b.JPG","c.jpg","d.jpg","e.mp4","f.mp4"],
          b"0", json!({"jpg":4,"mp4":2}));
}

#[test]
fn compare_the_actual_preconsent_fields() {
    let pdf = message(&["Start.pdf"], "Thor");
    let other = message(&["另一个名字.PDF"], "Thor");
    assert_eq!(pdf.0, other.0);
    assert_ne!(pdf.1, other.1);
    let changed = |name: &str| {
        let other = message(&[name], "Thor").0;
        let left = tlvs(unwrap(&pdf.0, 7).unwrap()).unwrap();
        let right = tlvs(unwrap(&other, 7).unwrap()).unwrap();
        assert!(left.iter().map(|f| f.0).eq(right.iter().map(|f| f.0)));
        left.iter().zip(right.iter()).filter_map(|(a,b)| (a.1 != b.1).then_some(a.0))
            .collect::<Vec<_>>()
    };
    assert_eq!(changed("Start.txt"), [7]);
    assert_eq!(changed("Start.docx"), [7]);
    assert_eq!(changed("Start.jpg"), [1, 7]);
    assert_eq!(changed("Start.png"), [1, 7]);
}
