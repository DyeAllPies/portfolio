//! Runs the shared fixture table (the gateway's C# test reads the same file)
//! through `check`. A regression guard over the cases in the table, not a
//! proof of parity beyond them.

use hl7_validator::{check, Issue, Verdict};
use serde_json::Value;
use std::path::PathBuf;

fn repo_path(relative: &str) -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("..")
        .join(relative)
}

fn expected(case: &Value) -> Verdict {
    let issues: Vec<Issue> = case["issues"]
        .as_array()
        .expect("issues is an array")
        .iter()
        .map(|i| {
            Issue::new(
                i["location"].as_str().expect("location"),
                i["message"].as_str().expect("message"),
            )
        })
        .collect();
    if let Some(parse_error) = case["parseError"].as_str() {
        assert!(issues.is_empty(), "a parse error carries no issues");
        return Verdict {
            code: "AR",
            issues: vec![Issue::new("message", parse_error)],
        };
    }
    let code = if issues.is_empty() { "AA" } else { "AE" };
    Verdict { code, issues }
}

#[test]
fn every_case_in_the_table_gets_the_recorded_verdict() {
    let path = repo_path("gateway/tests/LabGateway.Tests/Fixtures/validator-cases.json");
    let text = std::fs::read_to_string(&path).expect("fixture table is readable");
    let cases: Vec<Value> = serde_json::from_str(&text).expect("fixture table is JSON");
    assert!(
        cases.len() >= 40,
        "the table looks truncated: {} cases",
        cases.len()
    );

    let mut mismatches = 0;
    for case in &cases {
        let name = case["name"].as_str().expect("name");
        let message = case["message"].as_str().expect("message");
        let got = check(message);
        let want = expected(case);
        if got != want {
            mismatches += 1;
            println!("MISMATCH {name}");
            println!("  want {want:?}");
            println!("  got  {got:?}");
        }
    }
    assert_eq!(mismatches, 0, "{mismatches} case(s) differ from the table");
}

#[test]
fn the_sample_message_is_accepted() {
    let path = repo_path("gateway/samples/oru_r01_cbc_glucose.hl7");
    let text = std::fs::read_to_string(&path).expect("sample is readable");
    let verdict = check(&text);
    assert_eq!(
        verdict,
        Verdict {
            code: "AA",
            issues: vec![]
        }
    );
}
