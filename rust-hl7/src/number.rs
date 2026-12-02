//! A model of .NET `decimal.TryParse(s, NumberStyles.Float, InvariantCulture)`:
//! whether a string reads as a number the gateway accepts as an NM value.
//!
//! Accepted: optional .NET white space (U+0009-U+000D, U+0020) on both sides,
//! optional trailing NUL characters, an optional sign, ASCII digits with at
//! most one `.` and at least one digit, an optional exponent (`e`/`E`, an
//! optional sign, at least one digit), and a value that fits a .NET `decimal`
//! (a value too small for one rounds to zero and still parses).

/// Digits kept in the parse buffer; further digits only mark a non-zero tail.
const MAX_DIGITS: usize = 50;
/// Decimal digits a .NET `decimal` holds.
const DECIMAL_PRECISION: i64 = 29;

fn is_white(c: char) -> bool {
    c == ' ' || ('\t'..='\r').contains(&c)
}

/// Whether .NET reads `s` as a `decimal` under `NumberStyles.Float`.
pub fn parses_as_decimal(s: &str) -> bool {
    let chars: Vec<char> = s.chars().collect();
    let n = chars.len();
    let mut i = 0;

    while i < n && is_white(chars[i]) {
        i += 1;
    }
    let mut negative = false;
    if i < n && (chars[i] == '+' || chars[i] == '-') {
        negative = chars[i] == '-';
        i += 1;
    }
    let _ = negative; // the sign does not change whether the value fits

    // Mantissa digits and the position of the decimal point.
    let mut digits: Vec<u8> = Vec::new();
    let mut has_nonzero_tail = false;
    let mut scale: i64 = 0;
    let mut saw_digit = false;
    let mut saw_nonzero = false;
    let mut in_fraction = false;
    while i < n {
        let ch = chars[i];
        if ch.is_ascii_digit() {
            saw_digit = true;
            if ch != '0' || saw_nonzero {
                if digits.len() < MAX_DIGITS {
                    digits.push(ch as u8);
                } else if ch != '0' {
                    has_nonzero_tail = true;
                }
                if !in_fraction {
                    scale += 1;
                }
                saw_nonzero = true;
            } else if in_fraction {
                scale -= 1;
            }
        } else if ch == '.' && !in_fraction {
            in_fraction = true;
        } else {
            break;
        }
        i += 1;
    }
    if !saw_digit {
        return false;
    }

    // An exponent only counts when it has a digit; otherwise the `e` is left over.
    if i < n && (chars[i] == 'e' || chars[i] == 'E') {
        let mut j = i + 1;
        let mut exp_negative = false;
        if j < n && (chars[j] == '+' || chars[j] == '-') {
            exp_negative = chars[j] == '-';
            j += 1;
        }
        if j < n && chars[j].is_ascii_digit() {
            let mut exp: i64 = 0;
            while j < n && chars[j].is_ascii_digit() {
                exp = exp * 10 + i64::from(chars[j] as u8 - b'0');
                j += 1;
                if exp > 1000 {
                    exp = 9999;
                    while j < n && chars[j].is_ascii_digit() {
                        j += 1;
                    }
                }
            }
            scale += if exp_negative { -exp } else { exp };
            i = j;
        }
    }

    while i < n && is_white(chars[i]) {
        i += 1;
    }
    if chars[i..].iter().any(|&c| c != '\0') {
        return false;
    }

    fits_decimal(&digits, scale, has_nonzero_tail)
}

/// Whether digits `0.d1d2... x 10^scale` fit a .NET `decimal`, after the same
/// rounding step .NET takes (round half to even at the last digit it keeps).
fn fits_decimal(digits: &[u8], scale: i64, has_nonzero_tail: bool) -> bool {
    let at = |p: usize| -> u32 { digits.get(p).map_or(0, |&d| u32::from(d)) };
    let mut p = 0;
    let mut c = at(p);
    let mut e = scale;
    if c == 0 {
        return true; // zero, of any scale
    }
    if e > DECIMAL_PRECISION {
        return false;
    }

    let zero = u32::from(b'0');
    let mut low64: u64 = 0;
    while e > -28 {
        e -= 1;
        low64 = low64 * 10 + u64::from(c - zero);
        p += 1;
        c = at(p);
        if low64 >= u64::MAX / 10 {
            break;
        }
        if c == 0 {
            while e > 0 {
                e -= 1;
                low64 *= 10;
                if low64 >= u64::MAX / 10 {
                    break;
                }
            }
            break;
        }
    }

    // The 96-bit value: high 32 bits above low64.
    let mut value = u128::from(low64);
    let five = u32::from(b'5');
    loop {
        let high = (value >> 64) as u32;
        let low = value as u64;
        let room = high < u32::MAX / 10
            || (high == u32::MAX / 10
                && (low < 0x9999_9999_9999_9999 || (low == 0x9999_9999_9999_9999 && c <= five)));
        if !((e > 0 || (c != 0 && e > -28)) && room) {
            break;
        }
        value *= 10;
        if c != 0 {
            value += u128::from(c - zero);
            p += 1;
            c = at(p);
        }
        e -= 1;
    }

    if c >= five {
        let mut round_up = true;
        if c == five && value & 1 == 0 {
            p += 1;
            c = at(p);
            let mut zero_tail = !has_nonzero_tail;
            while c != 0 && zero_tail {
                zero_tail &= c == zero;
                p += 1;
                c = at(p);
            }
            if zero_tail {
                round_up = false; // exactly half, and the kept digit is even
            }
        }
        if round_up {
            value += 1;
            if value >> 96 != 0 {
                // .NET carries the overflow into the scale (value / 10, rounded up).
                e += 1;
            }
        }
    }
    e <= 0
}

#[cfg(test)]
mod tests {
    use super::parses_as_decimal;

    #[test]
    fn plain_numbers_parse() {
        for s in [
            "10", "-1.5", "+2", ".5", "5.", "1e3", "1E-3", "0", "-0.0", "007",
        ] {
            assert!(parses_as_decimal(s), "{s:?}");
        }
    }

    #[test]
    fn malformed_numbers_do_not() {
        for s in [
            "",
            " ",
            "1e",
            "e5",
            "+",
            "-",
            ".",
            "1,5",
            "1 2",
            "0x10",
            "NaN",
            "Infinity",
            "abc",
            "1e+",
            "--1",
            "+-1",
            "1.2.3",
            "1e5.5",
            "1f",
            "\u{ff11}\u{ff12}",
            "\u{a0}12",
        ] {
            assert!(!parses_as_decimal(s), "{s:?}");
        }
    }

    #[test]
    fn white_space_and_trailing_nuls_are_allowed_around_a_number() {
        for s in [" 12 ", "\t12\r\n", "\u{b}12\u{c}", "12\0", "12 \0\0"] {
            assert!(parses_as_decimal(s), "{s:?}");
        }
        for s in [
            "\u{0}12",
            "12\0 ",
            "12\x0012",
            "- 1",
            "\u{85}12",
            "12\u{2003}",
        ] {
            assert!(!parses_as_decimal(s), "{s:?}");
        }
    }

    #[test]
    fn the_value_must_fit_a_decimal() {
        for s in [
            "1e28",
            "79228162514264337593543950335",
            "-79228162514264337593543950335",
            "1e-30",
            "0e999",
            "1e-99999",
            "0.0000000000000000000000000001",
        ] {
            assert!(parses_as_decimal(s), "{s:?}");
        }
        for s in [
            "1e29",
            "79228162514264337593543950336",
            "1e99999",
            "100000000000000000000000000000",
        ] {
            assert!(!parses_as_decimal(s), "{s:?}");
        }
    }
}
