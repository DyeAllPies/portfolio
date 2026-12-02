//! HL7 v2 (ER7 "pipe") parser. A port of the gateway's `Hl7Message`: the
//! encoding characters come from the first line, CR, LF or CRLF end a segment,
//! and the standard escape sequences are resolved in component values.
//!
//! The message borrows its input: segment and field text are slices of it, and
//! a value is copied only when an escape sequence in it is resolved.

use std::borrow::Cow;
use std::fmt;

/// The five encoding characters read from the first line.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Encoding {
    pub field: char,
    pub component: char,
    pub repetition: char,
    pub escape: char,
    pub subcomponent: char,
}

impl Encoding {
    /// Resolve `\F\ \S\ \T\ \R\ \E\`; any other escape passes through as written.
    /// The value is returned as is (no copy) when no escape is resolved.
    pub fn unescape<'a>(&self, value: &'a str) -> Cow<'a, str> {
        if !value.contains(self.escape) {
            return Cow::Borrowed(value);
        }
        let esc_len = self.escape.len_utf8();
        let mut out = String::with_capacity(value.len());
        let mut resolved = false;
        let mut i = 0;
        while i < value.len() {
            let Some(ch) = value[i..].chars().next() else {
                break;
            };
            if ch != self.escape {
                out.push(ch);
                i += ch.len_utf8();
                continue;
            }
            let after = i + esc_len;
            let Some(rel) = value[after..].find(self.escape) else {
                out.push_str(&value[i..]);
                break;
            };
            let end = after + rel;
            match &value[after..end] {
                "F" => {
                    out.push(self.field);
                    resolved = true;
                }
                "S" => {
                    out.push(self.component);
                    resolved = true;
                }
                "T" => {
                    out.push(self.subcomponent);
                    resolved = true;
                }
                "R" => {
                    out.push(self.repetition);
                    resolved = true;
                }
                "E" => {
                    out.push(self.escape);
                    resolved = true;
                }
                _ => out.push_str(&value[i..end + esc_len]),
            }
            i = end + esc_len;
        }
        if resolved {
            Cow::Owned(out)
        } else {
            Cow::Borrowed(value)
        }
    }
}

/// A message that cannot be parsed; the text is the gateway's, byte for byte.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ParseError(String);

impl ParseError {
    fn new(message: impl Into<String>) -> Self {
        ParseError(message.into())
    }

    pub fn message(&self) -> &str {
        &self.0
    }
}

impl fmt::Display for ParseError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for ParseError {}

/// One segment. Field numbers follow the HL7 standard: for MSH, MSH-1 is the
/// field separator itself and MSH-2 the encoding characters.
#[derive(Debug, Clone)]
pub struct Segment<'a> {
    id: &'a str,
    fields: Vec<&'a str>,
    enc: Encoding,
}

impl<'a> Segment<'a> {
    fn parse(line: &'a str, enc: Encoding, separator: &'a str) -> Result<Self, ParseError> {
        let parts: Vec<&'a str> = line.split(enc.field).collect();
        let id = parts[0];
        if id.encode_utf16().count() != 3 {
            return Err(ParseError::new(format!("Bad segment id '{id}'.")));
        }
        let fields = if id == "MSH" {
            // parts[1] is MSH-2; insert MSH-1 (the separator) so index == field number.
            let mut fields = Vec::with_capacity(parts.len() + 1);
            fields.push(id);
            fields.push(separator);
            fields.extend_from_slice(&parts[1..]);
            fields
        } else {
            parts
        };
        Ok(Segment { id, fields, enc })
    }

    pub fn id(&self) -> &'a str {
        self.id
    }

    /// The raw field (all repetitions), or empty.
    pub fn raw(&self, field: usize) -> &'a str {
        self.fields.get(field).copied().unwrap_or("")
    }

    /// Field n, component c, repetition r (all 1-based), unescaped; empty when absent.
    pub fn get(&self, field: usize, component: usize, repetition: usize) -> Cow<'a, str> {
        let raw = self.raw(field);
        if raw.is_empty() {
            return Cow::Borrowed("");
        }
        if self.id == "MSH" && field <= 2 {
            return Cow::Borrowed(raw);
        }

        if repetition < 1 {
            return Cow::Borrowed("");
        }
        let Some(rep) = raw.split(self.enc.repetition).nth(repetition - 1) else {
            return Cow::Borrowed("");
        };
        if component < 1 {
            return Cow::Borrowed("");
        }
        let Some(mut value) = rep.split(self.enc.component).nth(component - 1) else {
            return Cow::Borrowed("");
        };
        if let Some(sub) = value.find(self.enc.subcomponent) {
            value = &value[..sub];
        }
        self.enc.unescape(value)
    }

    /// How many repetitions field n holds (0 when it is empty).
    pub fn repetitions(&self, field: usize) -> usize {
        let raw = self.raw(field);
        if raw.is_empty() {
            0
        } else {
            raw.split(self.enc.repetition).count()
        }
    }
}

/// A parsed message; it borrows the text it was parsed from.
#[derive(Debug, Clone)]
pub struct Message<'a> {
    encoding: Encoding,
    segments: Vec<Segment<'a>>,
}

impl<'a> Message<'a> {
    pub fn parse(text: &'a str) -> Result<Message<'a>, ParseError> {
        let empty = || ParseError::new("The message is empty.");
        if text.chars().all(char::is_whitespace) {
            return Err(empty());
        }

        let lines: Vec<&'a str> = text
            .split(['\r', '\n'])
            .map(str::trim)
            .filter(|l| !l.is_empty())
            .collect();
        let first = *lines.first().ok_or_else(empty)?;

        let not_msh = || ParseError::new("The message must start with an MSH segment.");
        if !first.starts_with("MSH") || first.encode_utf16().count() < 8 {
            return Err(not_msh());
        }
        let mut chars = first.char_indices().skip(3);
        let mut next = || chars.next();
        let (Some((sep_at, field)), Some((_, component)), Some((_, repetition))) =
            (next(), next(), next())
        else {
            return Err(not_msh());
        };
        let (Some((_, escape)), Some((_, subcomponent))) = (next(), next()) else {
            return Err(not_msh());
        };
        let encoding = Encoding {
            field,
            component,
            repetition,
            escape,
            subcomponent,
        };
        let separator = &first[sep_at..sep_at + field.len_utf8()];

        let segments = lines
            .iter()
            .map(|l| Segment::parse(l, encoding, separator))
            .collect::<Result<Vec<_>, _>>()?;
        Ok(Message { encoding, segments })
    }

    pub fn encoding(&self) -> &Encoding {
        &self.encoding
    }

    pub fn segments(&self) -> &[Segment<'a>] {
        &self.segments
    }

    /// The MSH segment (the first one).
    pub fn msh(&self) -> &Segment<'a> {
        &self.segments[0]
    }

    pub fn all<'m>(&'m self, id: &'m str) -> impl Iterator<Item = &'m Segment<'a>> + 'm {
        self.segments.iter().filter(move |s| s.id == id)
    }

    pub fn first(&self, id: &str) -> Option<&Segment<'a>> {
        self.segments.iter().find(|s| s.id == id)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const SAMPLE: &str = "MSH|^~\\&|SYNTHLAB|SYNTH-HOSP|LABGATEWAY|DEMO|20261130143000-0300||ORU^R01^ORU_R01|MSG00001|P|2.5.1\r\
PID|1||SYN000123^^^SYNTHMRN^MR||TESTPATIENT^ALPHA||19850412|F\r\
OBR|1|ORD5001\rOBX|1|NM|718-7^Hgb^LN||10.9|g/dL\rOBX|2|NM|6690-2^Wbc^LN||7.2|10*3/uL\r\
OBR|2|ORD5002\rOBX|1|NM|2345-7^Glu^LN||98|mg/dL\rNTE|1||Fasting sample.\r";
    const HEAD: &str = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1";

    fn parse(text: &str) -> Message<'_> {
        Message::parse(text).expect("parses")
    }

    #[test]
    fn msh_fields_follow_standard_numbering() {
        let msg = parse(SAMPLE);
        let msh = msg.msh();
        assert_eq!(msh.get(1, 1, 1), "|");
        assert_eq!(msh.get(2, 1, 1), "^~\\&");
        assert_eq!(msh.get(3, 1, 1), "SYNTHLAB");
        assert_eq!(msh.get(9, 1, 1), "ORU");
        assert_eq!(msh.get(9, 2, 1), "R01");
        assert_eq!(msh.get(10, 1, 1), "MSG00001");
        assert_eq!(msh.get(12, 1, 1), "2.5.1");
    }

    #[test]
    fn segments_and_components_are_split() {
        let msg = parse(SAMPLE);
        assert_eq!(msg.segments().len(), 8);
        assert_eq!(msg.all("OBR").count(), 2);
        assert_eq!(msg.all("OBX").count(), 3);
        let pid = msg.first("PID").unwrap();
        assert_eq!(pid.id(), "PID");
        assert_eq!(pid.get(3, 1, 1), "SYN000123");
        assert_eq!(pid.get(3, 4, 1), "SYNTHMRN");
        assert_eq!(pid.get(5, 1, 1), "TESTPATIENT");
        assert_eq!(pid.get(5, 2, 1), "ALPHA");
    }

    #[test]
    fn any_line_terminator_is_accepted() {
        for eol in ["\r", "\n", "\r\n"] {
            let text = SAMPLE.replace('\r', eol);
            assert_eq!(parse(&text).segments().len(), 8, "{eol:?}");
        }
    }

    #[test]
    fn escape_sequences_are_resolved() {
        let text = format!("{HEAD}\rNTE|1||a \\F\\ b \\S\\ c \\E\\ d \\X41\\");
        let msg = parse(&text);
        assert_eq!(
            msg.first("NTE").unwrap().get(3, 1, 1),
            "a | b ^ c \\ d \\X41\\"
        );
    }

    #[test]
    fn unescaped_values_are_borrowed_and_resolved_ones_owned() {
        let text = format!("{HEAD}\rNTE|1||plain|a\\F\\b|\\X41\\");
        let msg = parse(&text);
        let nte = msg.first("NTE").unwrap();
        assert!(matches!(nte.get(3, 1, 1), Cow::Borrowed("plain")));
        assert!(matches!(nte.get(4, 1, 1), Cow::Owned(_)));
        assert!(matches!(nte.get(5, 1, 1), Cow::Borrowed("\\X41\\")));
    }

    #[test]
    fn an_unterminated_escape_is_kept() {
        let text = format!("{HEAD}\rNTE|1||a\\Fb");
        assert_eq!(parse(&text).first("NTE").unwrap().get(3, 1, 1), "a\\Fb");
    }

    #[test]
    fn the_subcomponent_cut_happens_before_unescaping() {
        let text = format!("{HEAD}\rNTE|1||x&y\\T\\z");
        assert_eq!(parse(&text).first("NTE").unwrap().get(3, 1, 1), "x");
        let text = format!("{HEAD}\rNTE|1||x\\T\\y&z");
        assert_eq!(parse(&text).first("NTE").unwrap().get(3, 1, 1), "x&y");
    }

    #[test]
    fn custom_encoding_characters_are_read_from_msh() {
        let msg = parse("MSH#*~\\&#A#B#C#D#20260101##ORU*R01#1#P#2.5.1\rPID#1##X1*Y*Z*AUTH");
        assert_eq!(msg.msh().get(9, 2, 1), "R01");
        assert_eq!(msg.first("PID").unwrap().get(3, 4, 1), "AUTH");
        assert_eq!(msg.encoding().field, '#');
        assert_eq!(msg.encoding().component, '*');
    }

    #[test]
    fn repetitions_are_counted_and_addressable() {
        let text = format!("{HEAD}\rPID|1||ID1^^^A~ID2^^^B");
        let msg = parse(&text);
        let pid = msg.first("PID").unwrap();
        assert_eq!(pid.repetitions(3), 2);
        assert_eq!(pid.repetitions(9), 0);
        assert_eq!(pid.get(3, 1, 2), "ID2");
        assert_eq!(pid.get(3, 1, 3), "");
        assert_eq!(pid.get(3, 1, 0), "");
    }

    #[test]
    fn malformed_input_is_an_error() {
        for text in ["", "   ", "PID|1||X", "MSH|"] {
            assert!(Message::parse(text).is_err(), "{text:?}");
        }
        assert_eq!(
            Message::parse("").unwrap_err().to_string(),
            "The message is empty."
        );
        assert_eq!(
            Message::parse("MSH|^~&").unwrap_err().message(),
            "The message must start with an MSH segment."
        );
    }

    #[test]
    fn the_first_bad_segment_id_is_named() {
        let text = format!("{HEAD}\rPID|1\rXY|1\rABCD|2");
        assert_eq!(
            Message::parse(&text).unwrap_err().to_string(),
            "Bad segment id 'XY'."
        );
    }

    #[test]
    fn missing_fields_read_as_empty() {
        let text = format!("{HEAD}\rPID|1||X");
        let msg = parse(&text);
        let pid = msg.first("PID").unwrap();
        assert_eq!(pid.get(99, 1, 1), "");
        assert_eq!(pid.get(3, 9, 1), "");
        assert_eq!(pid.raw(99), "");
    }

    #[test]
    fn segment_lines_are_trimmed_with_unicode_white_space() {
        let text = format!("{HEAD}\r\u{a0} PID|1||X \u{3000}\r");
        let msg = parse(&text);
        assert_eq!(msg.segments().len(), 2);
        assert_eq!(msg.first("PID").unwrap().get(3, 1, 1), "X");
    }

    #[test]
    fn multi_byte_text_is_sliced_on_char_boundaries() {
        let text = format!("{HEAD}\rNTE|1||h\u{e9}llo^w\u{f6}rld&\u{fc}");
        let nte_text = Message::parse(&text).unwrap();
        let nte = nte_text.first("NTE").unwrap();
        assert_eq!(nte.get(3, 1, 1), "h\u{e9}llo");
        assert_eq!(nte.get(3, 2, 1), "w\u{f6}rld");
    }
}
