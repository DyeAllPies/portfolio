//! An HL7 v2 parser and ORU^R01 validator that gives the gateway's verdicts.
//!
//! [`check`] is the gateway's ingest decision for one message: a parse error
//! is `AR` with one issue at location `message`; validation issues are `AE`;
//! none is `AA`. One fixture table, read by a Rust test and a C# test, holds
//! the two to the same answers.

pub mod number;
pub mod parse;
pub mod validate;
#[cfg(target_arch = "wasm32")]
mod wasm;

pub use number::parses_as_decimal;
pub use parse::{Encoding, Message, ParseError, Segment};
pub use validate::{validate_oru, Issue};

/// The acknowledgement code and the issues behind it.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Verdict {
    pub code: &'static str,
    pub issues: Vec<Issue>,
}

/// Parse and validate one message text.
pub fn check(text: &str) -> Verdict {
    let msg = match Message::parse(text) {
        Ok(msg) => msg,
        Err(err) => {
            return Verdict {
                code: "AR",
                issues: vec![Issue::new("message", err.message())],
            }
        }
    };
    let issues = validate_oru(&msg);
    let code = if issues.is_empty() { "AA" } else { "AE" };
    Verdict { code, issues }
}

/// The verdict of [`check`] as one JSON string:
/// `{"code":"AE","issues":[{"location":"MSH-9","message":"..."}]}`.
/// `issues` is always present and is `[]` when empty.
pub fn verdict_json(text: &str) -> String {
    let verdict = check(text);
    // Built by hand: `serde_json::json!` makes a map that sorts its keys, so
    // it would not hold the documented key order.
    let quote = |s: &str| serde_json::Value::from(s).to_string();
    let issues: Vec<String> = verdict
        .issues
        .iter()
        .map(|i| {
            format!(
                "{{\"location\":{},\"message\":{}}}",
                quote(&i.location),
                quote(&i.message)
            )
        })
        .collect();
    format!(
        "{{\"code\":{},\"issues\":[{}]}}",
        quote(verdict.code),
        issues.join(",")
    )
}

#[cfg(test)]
mod tests {
    use super::*;

    const HEAD: &str = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\r";

    #[test]
    fn a_parse_error_is_ar_with_one_issue_at_message() {
        let v = check("");
        assert_eq!(v.code, "AR");
        assert_eq!(v.issues, [Issue::new("message", "The message is empty.")]);
    }

    #[test]
    fn issues_are_ae_and_none_is_aa() {
        let v = check(&format!("{HEAD}PID|1||X"));
        assert_eq!(v.code, "AE");
        assert_eq!(
            v.issues,
            [Issue::new("OBR", "At least one OBR segment is required.")]
        );
        let v = check(&format!("{HEAD}PID|1||X\rOBR|1"));
        assert_eq!(
            v,
            Verdict {
                code: "AA",
                issues: vec![]
            }
        );
    }
}
