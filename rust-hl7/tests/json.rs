//! `verdict_json` against the fixture table and a few shape and escaping cases.

use hl7_validator::verdict_json;
use serde_json::Value;
use std::path::PathBuf;

const HEAD: &str = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\r";

fn repo_path(relative: &str) -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .join(relative)
}

#[test]
fn the_sample_message_is_exactly_aa_with_no_issues() {
    let text = std::fs::read_to_string(repo_path("gateway/samples/oru_r01_cbc_glucose.hl7"))
        .expect("sample is readable");
    assert_eq!(verdict_json(&text), r#"{"code":"AA","issues":[]}"#);
}

#[test]
fn the_malformed_sample_gets_its_one_issue() {
    let text = std::fs::read_to_string(repo_path("engine/samples/oru_malformed.hl7"))
        .expect("sample is readable");
    assert_eq!(
        verdict_json(&text),
        r#"{"code":"AE","issues":[{"location":"OBX[1]-5","message":"NM value 'abc' is not a number."}]}"#
    );
}

#[test]
fn an_adt_message_is_ae_with_an_msh_9_issue() {
    let text = "MSH|^~\\&|A|B|C|D|20260101||ADT^A01|C1|P|2.5.1\rPID|1||X\rOBR|1";
    let raw = verdict_json(text);
    assert!(raw.starts_with(r#"{"code":"AE","issues":[{"location":"MSH-9","message":""#));
    let v: Value = serde_json::from_str(&raw).expect("valid JSON");
    assert_eq!(v["code"], "AE");
    assert!(v["issues"]
        .as_array()
        .expect("issues array")
        .iter()
        .any(|i| i["location"] == "MSH-9"));
}

#[test]
fn quote_backslash_and_tab_in_an_issue_round_trip() {
    let text = format!("{HEAD}PID|1||X\rOBR|1\rOBX|1|Z\"\\\tx|1^T^L||5");
    let raw = verdict_json(&text);
    let v: Value = serde_json::from_str(&raw).expect("valid JSON");
    let message = v["issues"][0]["message"].as_str().expect("message");
    assert!(message.contains('"'), "{message}");
    assert!(message.contains('\\'), "{message}");
    assert!(message.contains('\t'), "{message}");
    assert!(!raw.contains('\t'), "a raw tab must be escaped: {raw}");
}

#[test]
fn every_case_in_the_table_round_trips_through_json() {
    let text = std::fs::read_to_string(repo_path(
        "gateway/tests/LabGateway.Tests/Fixtures/validator-cases.json",
    ))
    .expect("fixture table is readable");
    let cases: Vec<Value> = serde_json::from_str(&text).expect("fixture table is JSON");
    assert!(cases.len() >= 40, "the table looks truncated");

    let mut mismatches = 0;
    for case in &cases {
        let name = case["name"].as_str().expect("name");
        let message = case["message"].as_str().expect("message");
        let got: Value = serde_json::from_str(&verdict_json(message)).expect("valid JSON");
        let want = if let Some(parse_error) = case["parseError"].as_str() {
            serde_json::json!({
                "code": "AR",
                "issues": [{"location": "message", "message": parse_error}],
            })
        } else {
            let code = if case["issues"].as_array().expect("issues").is_empty() {
                "AA"
            } else {
                "AE"
            };
            serde_json::json!({"code": code, "issues": case["issues"]})
        };
        if got != want {
            mismatches += 1;
            println!("MISMATCH {name}\n  want {want}\n  got  {got}");
        }
    }
    assert_eq!(mismatches, 0, "{mismatches} case(s) differ from the table");
}
