//! Structural checks an ORU^R01 must pass before it is mapped: MSH, PID, then
//! one or more OBR, each followed by its OBX results. A port of the gateway's
//! `OruValidator`; every issue string is the gateway's, byte for byte.

use crate::number::parses_as_decimal;
use crate::parse::Message;

/// One finding: where it is and what is wrong.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Issue {
    pub location: String,
    pub message: String,
}

impl Issue {
    pub fn new(location: impl Into<String>, message: impl Into<String>) -> Self {
        Issue {
            location: location.into(),
            message: message.into(),
        }
    }
}

const VALUE_TYPES: [&str; 7] = ["NM", "ST", "TX", "FT", "CE", "CWE", "SN"];
const RESULT_STATUSES: [&str; 8] = ["F", "P", "C", "X", "R", "I", "D", "W"];

pub fn validate_oru(msg: &Message<'_>) -> Vec<Issue> {
    let mut issues = Vec::new();
    let msh = msg.msh();

    if msh.get(9, 1, 1) != "ORU" || msh.get(9, 2, 1) != "R01" {
        issues.push(Issue::new(
            "MSH-9",
            format!(
                "Expected ORU^R01, got '{}^{}'.",
                msh.get(9, 1, 1),
                msh.get(9, 2, 1)
            ),
        ));
    }
    if msh.get(10, 1, 1).is_empty() {
        issues.push(Issue::new("MSH-10", "Message control id is required."));
    }
    if !msh.get(12, 1, 1).starts_with("2.") {
        issues.push(Issue::new(
            "MSH-12",
            format!("Unsupported HL7 version '{}'.", msh.get(12, 1, 1)),
        ));
    }

    match msg.first("PID") {
        None => issues.push(Issue::new("PID", "A PID segment is required.")),
        Some(pid) if pid.get(3, 1, 1).is_empty() => {
            issues.push(Issue::new("PID-3", "A patient identifier is required."));
        }
        Some(_) => {}
    }

    if msg.all("OBR").next().is_none() {
        issues.push(Issue::new("OBR", "At least one OBR segment is required."));
    }

    let mut seen_obr = false;
    let mut obx_index = 0;
    for seg in msg.segments() {
        if seg.id() == "OBR" {
            seen_obr = true;
        }
        if seg.id() != "OBX" {
            continue;
        }
        obx_index += 1;
        let loc = format!("OBX[{obx_index}]");
        if !seen_obr {
            issues.push(Issue::new(loc.clone(), "OBX appears before any OBR."));
        }
        let vt = seg.get(2, 1, 1);
        if !VALUE_TYPES.contains(&&*vt) {
            issues.push(Issue::new(
                format!("{loc}-2"),
                format!("Unsupported value type '{vt}'."),
            ));
        }
        if seg.get(3, 1, 1).is_empty() {
            issues.push(Issue::new(
                format!("{loc}-3"),
                "Observation identifier is required.",
            ));
        }
        let value = seg.get(5, 1, 1);
        if vt == "NM" && !value.is_empty() && !parses_as_decimal(&value) {
            issues.push(Issue::new(
                format!("{loc}-5"),
                format!("NM value '{value}' is not a number."),
            ));
        }
        let status = seg.get(11, 1, 1);
        if !RESULT_STATUSES.contains(&&*status) {
            issues.push(Issue::new(
                format!("{loc}-11"),
                format!("Unknown result status '{status}'."),
            ));
        }
    }

    issues
}

#[cfg(test)]
mod tests {
    use super::*;

    const HEAD: &str = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|C1|P|2.5.1\r";
    const VALID_OBX: &str = "OBX|1|NM|718-7^Hgb^LN||1|g/dL|||||F";

    fn issues(text: &str) -> Vec<Issue> {
        validate_oru(&Message::parse(text).expect("parses"))
    }

    fn has(issues: &[Issue], location: &str) -> bool {
        issues.iter().any(|i| i.location == location)
    }

    #[test]
    fn a_valid_message_has_no_issues() {
        let text = format!("{HEAD}PID|1||X\rOBR|1\r{VALID_OBX}");
        assert_eq!(issues(&text), []);
    }

    #[test]
    fn wrong_message_type_is_reported() {
        let text = "MSH|^~\\&|A|B|C|D|20260101||ADT^A01|C1|P|2.5.1\rPID|1||X\rOBR|1";
        let found = issues(text);
        assert_eq!(
            found,
            [Issue::new("MSH-9", "Expected ORU^R01, got 'ADT^A01'.")]
        );
    }

    #[test]
    fn each_structural_error_names_its_location() {
        let cases = [
            ("PID|1||\rOBR|1", "PID-3"),
            ("PID|1||X", "OBR"),
            (
                "PID|1||X\rOBX|1|NM|718-7^Hgb^LN||1|g/dL|||||F\rOBR|1",
                "OBX[1]",
            ),
            (
                "PID|1||X\rOBR|1\rOBX|1|NM|718-7^Hgb^LN||abc|g/dL|||||F",
                "OBX[1]-5",
            ),
            (
                "PID|1||X\rOBR|1\rOBX|1|ZZ|718-7^Hgb^LN||1|g/dL|||||F",
                "OBX[1]-2",
            ),
            (
                "PID|1||X\rOBR|1\rOBX|1|NM|^Hgb^LN||1|g/dL|||||F",
                "OBX[1]-3",
            ),
            (
                "PID|1||X\rOBR|1\rOBX|1|NM|718-7^Hgb^LN||1|g/dL|||||Q",
                "OBX[1]-11",
            ),
        ];
        for (body, location) in cases {
            let found = issues(&format!("{HEAD}{body}"));
            assert!(has(&found, location), "{body:?} -> {found:?}");
        }
    }

    #[test]
    fn obx_numbering_counts_every_obx_in_the_message() {
        let text = format!(
            "{HEAD}PID|1||X\rOBR|1\rOBX|1|NM|a^b||1|u|||||Q\rOBR|2\rOBX|1|NM|a^b||1|u|||||Q"
        );
        let locations: Vec<_> = issues(&text).into_iter().map(|i| i.location).collect();
        assert_eq!(locations, ["OBX[1]-11", "OBX[2]-11"]);
    }

    #[test]
    fn every_result_status_in_the_set_is_accepted() {
        for status in ["F", "P", "C", "X", "R", "I", "D", "W"] {
            let text = format!("{HEAD}PID|1||X\rOBR|1\rOBX|1|NM|a^b||1|u|||||{status}");
            assert_eq!(issues(&text), [], "{status}");
        }
    }

    #[test]
    fn issue_strings_are_the_gateways() {
        let text = "MSH|^~\\&|A|B|C|D|20260101||ORU^R02||P|3.0\rOBX|1|ZZ|||x\r";
        let found = issues(text);
        let strings: Vec<_> = found
            .iter()
            .map(|i| format!("{}: {}", i.location, i.message))
            .collect();
        assert_eq!(
            strings,
            [
                "MSH-9: Expected ORU^R01, got 'ORU^R02'.",
                "MSH-10: Message control id is required.",
                "MSH-12: Unsupported HL7 version '3.0'.",
                "PID: A PID segment is required.",
                "OBR: At least one OBR segment is required.",
                "OBX[1]: OBX appears before any OBR.",
                "OBX[1]-2: Unsupported value type 'ZZ'.",
                "OBX[1]-3: Observation identifier is required.",
                "OBX[1]-11: Unknown result status ''.",
            ]
        );
    }
}
