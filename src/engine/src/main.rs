// SPDX-License-Identifier: GPL-3.0-or-later
//! Short-lived offline decoder. No network, temp audio, or text in arguments.
#![forbid(unsafe_code)]
use std::{
    env, fs,
    io::{self, Read, Write},
    time::Instant,
};
use tinyasr::{Event, Files, Models, Options, Session, Transcription, Word};

fn append(text: &mut String, words: Vec<Word>) {
    for w in words {
        if w.text.is_empty() {
            continue;
        }
        if !text.is_empty() && !w.join && !text.ends_with('\n') {
            text.push(' ');
        }
        text.push_str(&w.text);
    }
}
#[derive(Default)]
struct Caption {
    stable: String,
    live: String,
}
impl Caption {
    fn update(&mut self, events: Vec<Event>) -> bool {
        let mut changed = false;
        for e in events {
            match e {
                Event::Commit(w) => {
                    append(&mut self.stable, w);
                    self.live.clear();
                }
                Event::Replace(w) => {
                    self.stable.clear();
                    append(&mut self.stable, w);
                    self.live.clear();
                }
                Event::Partial { open, tail } => {
                    self.live.clear();
                    append(&mut self.live, open);
                    append(&mut self.live, tail);
                }
                _ => continue,
            }
            changed = true;
        }
        changed
    }
    fn text(&self) -> String {
        if self.live.is_empty() {
            return self.stable.clone();
        }
        if self.stable.is_empty() {
            return self.live.clone();
        }
        format!("{} {}", self.stable, self.live)
    }
}
fn main() -> Result<(), Box<dyn std::error::Error>> {
    let exe = env::current_exe()?;
    let bin = exe.parent().ok_or("executable path")?;
    // Keep resources out of the signed MacOS code directory in an app bundle.
    let root = if cfg!(target_os = "macos") && bin.ends_with("Contents/MacOS") {
        bin.parent().ok_or("bundle path")?.join("Resources/models")
    } else {
        bin.join("models")
    };
    let read = |name: &str| fs::read(root.join(name));
    let mut m = Models::load(Files {
        asr: &read("en-ru-uk.tzf")?,
        vad: &read("silero_vad.onnx")?,
    })?;
    m.set_para(Some(&read("tinypar.tpar")?))?;
    m.set_threads(3);
    let mode = env::args().nth(1).ok_or("mode")?;
    let lang = env::args().nth(2).ok_or("language")?;
    let langs = match lang.as_str() {
        "ru" | "en" | "uk" => vec![lang.as_str()],
        "auto" => vec!["ru", "en", "uk"],
        _ => return Err("language".into()),
    };
    if !langs.iter().all(|l| m.langs().contains(l)) {
        return Err("model languages".into());
    }
    let retry = match mode.as_str() {
        "retry" => true,
        "live" => false,
        _ => return Err("mode".into()),
    };
    let start = Instant::now();
    let mut session = Session::new(
        &m,
        &langs,
        Options {
            start_lang: langs[0].to_owned(),
            clock: Some(Box::new(move || start.elapsed().as_secs_f64())),
            ..Default::default()
        },
    );
    let mut file = Vec::new();
    let mut caption = Caption::default();
    let (mut input, mut output) = (io::stdin().lock(), io::stdout().lock());
    let mut buf = Vec::new();
    loop {
        let mut len = [0u8; 4];
        input.read_exact(&mut len)?;
        let size = u32::from_le_bytes(len) as usize;
        if size > 128000 || size % 2 != 0 {
            return Err("frame".into());
        }
        buf.resize(size, 0);
        input.read_exact(&mut buf)?;
        let samples = buf
            .chunks_exact(2)
            .map(|p| i16::from_le_bytes([p[0], p[1]]) as f32 / 32768.0);
        let changed = if retry {
            file.extend(samples);
            if file.len() > 16000 * 610 {
                return Err("use streaming for longer audio".into());
            }
            if size == 0 {
                let decoder = Transcription::new(&m, &file, &langs, 4);
                drop(file);
                for words in decoder {
                    append(&mut caption.stable, words);
                }
                file = Vec::new();
            }
            false
        } else if size == 0 {
            caption.update(session.finish())
        } else {
            let pcm = samples.collect::<Vec<_>>();
            let mut changed = false;
            for block in pcm.chunks(5120) {
                changed |= caption.update(session.push(block))
            }
            changed
        };
        if changed || size == 0 {
            let text = caption.text();
            output.write_all(&(text.len() as i32).to_le_bytes())?;
            output.write_all(text.as_bytes())?;
        } else {
            output.write_all(&(-1i32).to_le_bytes())?;
        }
        output.flush()?;
        if size == 0 {
            break;
        }
    }
    Ok(())
}
