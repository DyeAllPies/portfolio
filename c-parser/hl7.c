#include "hl7.h"

#include <string.h>

static const hl7_span EMPTY = { "", 0 };

/* The idx-th (0-based) piece of span split on sep, or EMPTY. */
static hl7_span piece(hl7_span s, char sep, int idx)
{
    const char *p = s.ptr, *end = s.ptr + s.len;
    int i = 0;
    while (i < idx) {
        const char *q = memchr(p, sep, (size_t)(end - p));
        if (!q) return EMPTY;
        p = q + 1;
        i++;
    }
    const char *q = memchr(p, sep, (size_t)(end - p));
    hl7_span out = { p, (size_t)((q ? q : end) - p) };
    return out;
}

hl7_status hl7_parse(const char *text, size_t len, hl7_message *out)
{
    out->count = 0;
    const char *p = text, *end = text + len;

    while (p < end) {
        const char *q = p;
        while (q < end && *q != '\r' && *q != '\n') q++;
        /* trim surrounding blanks so pasted messages still parse */
        const char *a = p, *b = q;
        while (a < b && (*a == ' ' || *a == '\t')) a++;
        while (b > a && (b[-1] == ' ' || b[-1] == '\t')) b--;

        if (b > a) {
            if (out->count == HL7_MAX_SEGMENTS) return HL7_ERR_TOO_MANY_SEGMENTS;
            hl7_segment *seg = &out->segments[out->count];
            seg->line.ptr = a;
            seg->line.len = (size_t)(b - a);

            if (out->count == 0) {
                if (seg->line.len < 8 || memcmp(a, "MSH", 3) != 0) return HL7_ERR_NO_MSH;
                out->enc.field = a[3];
                out->enc.component = a[4];
                out->enc.repetition = a[5];
                out->enc.escape = a[6];
                out->enc.subcomponent = a[7];
            }
            if (seg->line.len < 3 || (seg->line.len > 3 && a[3] != out->enc.field))
                return HL7_ERR_BAD_SEGMENT_ID;
            memcpy(seg->id, a, 3);
            seg->id[3] = '\0';
            out->count++;
        }
        p = q + 1;
    }
    return out->count == 0 ? HL7_ERR_EMPTY : HL7_OK;
}

const hl7_segment *hl7_find(const hl7_message *msg, const char *id, size_t *from)
{
    size_t i = from ? *from : 0;
    for (; i < msg->count; i++) {
        if (memcmp(msg->segments[i].id, id, 3) == 0) {
            if (from) *from = i + 1;
            return &msg->segments[i];
        }
    }
    if (from) *from = msg->count;
    return NULL;
}

hl7_span hl7_get(const hl7_message *msg, const hl7_segment *seg,
                 int field, int repetition, int component, int subcomponent)
{
    const hl7_encoding *e = &msg->enc;
    int is_msh = memcmp(seg->id, "MSH", 3) == 0;
    hl7_span f;

    if (field < 1) return EMPTY;
    if (is_msh) {
        if (field == 1) { hl7_span sep = { seg->line.ptr + 3, 1 }; return sep; }
        /* MSH-2 onwards: piece n-1 of the line, and MSH-2 is never split. */
        f = piece(seg->line, e->field, field - 1);
        if (field == 2) return f;
    } else {
        f = piece(seg->line, e->field, field);
    }

    if (repetition > 0) f = piece(f, e->repetition, repetition - 1);
    else if (component > 0) f = piece(f, e->repetition, 0);
    if (component > 0) f = piece(f, e->component, component - 1);
    if (subcomponent > 0) f = piece(f, e->subcomponent, subcomponent - 1);
    return f;
}

size_t hl7_unescape(const hl7_encoding *enc, hl7_span s, char *buf, size_t cap)
{
    size_t n = 0;
    if (cap == 0) return 0;
    for (size_t i = 0; i < s.len && n + 1 < cap; i++) {
        char c = s.ptr[i];
        if (c == enc->escape) {
            const char *close = memchr(s.ptr + i + 1, enc->escape, s.len - i - 1);
            if (close && close == s.ptr + i + 2) {
                char rep = 0;
                switch (s.ptr[i + 1]) {
                case 'F': rep = enc->field; break;
                case 'S': rep = enc->component; break;
                case 'T': rep = enc->subcomponent; break;
                case 'R': rep = enc->repetition; break;
                case 'E': rep = enc->escape; break;
                }
                if (rep) { buf[n++] = rep; i += 2; continue; }
            }
        }
        buf[n++] = c;
    }
    buf[n] = '\0';
    return n;
}

int hl7_span_eq(hl7_span s, const char *str)
{
    size_t l = strlen(str);
    return s.len == l && memcmp(s.ptr, str, l) == 0;
}

const char *hl7_status_str(hl7_status st)
{
    switch (st) {
    case HL7_OK: return "ok";
    case HL7_ERR_EMPTY: return "the message is empty";
    case HL7_ERR_NO_MSH: return "the message must start with an MSH segment";
    case HL7_ERR_BAD_SEGMENT_ID: return "bad segment id";
    case HL7_ERR_TOO_MANY_SEGMENTS: return "too many segments";
    }
    return "unknown";
}
