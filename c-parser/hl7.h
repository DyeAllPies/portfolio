/*
 * hl7.h: a small, allocation-free HL7 v2 (ER7) segment parser in C99.
 *
 * The parser does not copy the message. hl7_parse() indexes segments in
 * place, and every accessor returns an hl7_span (pointer + length) into the
 * caller's buffer. The buffer must outlive the message. The encoding
 * characters come from MSH-1 and MSH-2, as in the C# gateway's parser, and
 * field numbers follow the standard: for MSH, field 1 is the separator itself.
 */
#ifndef HL7_H
#define HL7_H

#include <stddef.h>

#define HL7_MAX_SEGMENTS 256

typedef struct {
    const char *ptr;
    size_t len;
} hl7_span;

typedef struct {
    char field, component, repetition, escape, subcomponent;
} hl7_encoding;

typedef struct {
    hl7_span line;      /* the whole segment, without its terminator */
    char id[4];         /* "MSH", "PID", ... NUL-terminated */
} hl7_segment;

typedef struct {
    hl7_encoding enc;
    hl7_segment segments[HL7_MAX_SEGMENTS];
    size_t count;
} hl7_message;

typedef enum {
    HL7_OK = 0,
    HL7_ERR_EMPTY,
    HL7_ERR_NO_MSH,
    HL7_ERR_BAD_SEGMENT_ID,
    HL7_ERR_TOO_MANY_SEGMENTS
} hl7_status;

/* Index the segments of text[0..len). CR, LF and CRLF all end a segment. */
hl7_status hl7_parse(const char *text, size_t len, hl7_message *out);

/* The first segment with this id at or after index *from (NULL = from 0);
 * on a hit, *from is set past it so a loop can walk repeats. */
const hl7_segment *hl7_find(const hl7_message *msg, const char *id, size_t *from);

/* Field n (1-based), repetition r, component c, subcomponent s; 0 for r/c/s
 * means "the whole thing at that level". A missing part is an empty span. */
hl7_span hl7_get(const hl7_message *msg, const hl7_segment *seg,
                 int field, int repetition, int component, int subcomponent);

/* Copy span into buf (size cap) resolving \F\ \S\ \T\ \R\ \E\; returns the
 * length written (always NUL-terminated when cap > 0). Unknown escapes pass through. */
size_t hl7_unescape(const hl7_encoding *enc, hl7_span span, char *buf, size_t cap);

/* 1 when the span equals the C string s. */
int hl7_span_eq(hl7_span span, const char *s);

const char *hl7_status_str(hl7_status st);

#endif
