//! The browser entry point: one function, `validate_oru`, text in, JSON out.

use crate::verdict_json;
use wasm_bindgen::prelude::*;

/// Exported to JavaScript as `validate_oru`; see [`verdict_json`] for the shape.
#[wasm_bindgen(js_name = validate_oru)]
pub fn validate_oru_json(text: &str) -> String {
    verdict_json(text)
}
