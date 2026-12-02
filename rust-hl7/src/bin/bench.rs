//! Throughput of this crate's parser on the sample message. The workload matches
//! `c-parser/bench.c` and `gateway/bench`: parse, then read MSH-10, PID-3.1, and
//! OBX-3.1 and OBX-5 of every OBX. Usage: bench [sample] [iterations]

use hl7_validator::parse::Message;
use std::hint::black_box;
use std::process;
use std::time::Instant;

fn one_pass(text: &str) -> usize {
    let message = match Message::parse(text) {
        Ok(m) => m,
        Err(e) => {
            eprintln!("parse failed: {e}");
            process::exit(1);
        }
    };
    let mut sum = message.msh().get(10, 1, 1).len();
    if let Some(pid) = message.first("PID") {
        sum += pid.get(3, 1, 1).len();
    }
    for obx in message.all("OBX") {
        sum += obx.get(3, 1, 1).len();
        sum += obx.get(5, 1, 1).len();
    }
    sum
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    let path = args
        .get(1)
        .map(String::as_str)
        .unwrap_or("../gateway/samples/oru_r01_cbc_glucose.hl7");
    let iters: u64 = match args.get(2) {
        Some(s) => match s.parse() {
            Ok(n) if n > 0 => n,
            _ => {
                eprintln!("iterations must be a positive integer, got {s}");
                process::exit(2);
            }
        },
        None => 1_000_000,
    };

    let bytes = match std::fs::read(path) {
        Ok(b) => b,
        Err(e) => {
            eprintln!("{path}: {e}");
            process::exit(2);
        }
    };
    let text = match String::from_utf8(bytes) {
        Ok(t) => t,
        Err(e) => {
            eprintln!("{path}: {e}");
            process::exit(2);
        }
    };

    let mut sink = 0usize;
    for _ in 0..iters / 10 {
        sink += one_pass(black_box(&text));
    }
    let t0 = Instant::now();
    for _ in 0..iters {
        sink += one_pass(black_box(&text));
    }
    let dt = t0.elapsed().as_secs_f64();
    black_box(sink);

    let n = iters as f64;
    println!(
        "rust: {iters} messages in {dt:.3} s = {:.0} msg/s ({:.2} us/msg, {} bytes each)",
        n / dt,
        dt / n * 1e6,
        text.len()
    );
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn one_pass_reads_the_c_workload() {
        let path = concat!(
            env!("CARGO_MANIFEST_DIR"),
            "/../gateway/samples/oru_r01_cbc_glucose.hl7"
        );
        let text = String::from_utf8(std::fs::read(path).unwrap()).unwrap();
        assert_eq!(one_pass(&text), 51);
    }
}
