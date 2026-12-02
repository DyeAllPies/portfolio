/* Unit tests for hl7.c: the same cases the C# gateway's ParserTests cover. */
#include "hl7.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int failures = 0, checks = 0;

#define CHECK(cond) do { checks++; if (!(cond)) { failures++; \
    fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #cond); } } while (0)
#define CHECK_SPAN(span, s) CHECK(hl7_span_eq((span), (s)))

static char *read_file(const char *path, size_t *len)
{
    FILE *f = fopen(path, "rb");
    if (!f) { perror(path); exit(2); }
    fseek(f, 0, SEEK_END);
    long n = ftell(f);
    fseek(f, 0, SEEK_SET);
    char *buf = malloc((size_t)n + 1);
    *len = fread(buf, 1, (size_t)n, f);
    buf[*len] = '\0';
    fclose(f);
    return buf;
}

static void test_sample(const char *path)
{
    size_t len;
    char *text = read_file(path, &len);
    hl7_message m;
    CHECK(hl7_parse(text, len, &m) == HL7_OK);
    CHECK(m.count == 10);

    const hl7_segment *msh = &m.segments[0];
    CHECK_SPAN(hl7_get(&m, msh, 1, 0, 0, 0), "|");
    CHECK_SPAN(hl7_get(&m, msh, 2, 0, 0, 0), "^~\\&");
    CHECK_SPAN(hl7_get(&m, msh, 3, 0, 0, 0), "SYNTHLAB");
    CHECK_SPAN(hl7_get(&m, msh, 9, 0, 1, 0), "ORU");
    CHECK_SPAN(hl7_get(&m, msh, 9, 0, 2, 0), "R01");
    CHECK_SPAN(hl7_get(&m, msh, 10, 0, 0, 0), "MSG00001");
    CHECK_SPAN(hl7_get(&m, msh, 12, 0, 0, 0), "2.5.1");

    const hl7_segment *pid = hl7_find(&m, "PID", NULL);
    CHECK(pid != NULL);
    CHECK_SPAN(hl7_get(&m, pid, 3, 0, 1, 0), "SYN000123");
    CHECK_SPAN(hl7_get(&m, pid, 3, 0, 4, 0), "SYNTHMRN");
    CHECK_SPAN(hl7_get(&m, pid, 5, 0, 2, 0), "ALPHA");
    CHECK_SPAN(hl7_get(&m, pid, 99, 0, 0, 0), "");
    CHECK_SPAN(hl7_get(&m, pid, 5, 0, 9, 0), "");

    size_t at = 0, obx = 0, obr = 0;
    while (hl7_find(&m, "OBX", &at)) obx++;
    at = 0;
    while (hl7_find(&m, "OBR", &at)) obr++;
    CHECK(obx == 4);
    CHECK(obr == 2);

    at = 0;
    const hl7_segment *first_obx = hl7_find(&m, "OBX", &at);
    CHECK_SPAN(hl7_get(&m, first_obx, 3, 0, 1, 0), "718-7");
    CHECK_SPAN(hl7_get(&m, first_obx, 5, 0, 0, 0), "10.9");
    CHECK_SPAN(hl7_get(&m, first_obx, 6, 0, 1, 0), "g/dL");
    free(text);
}

static void test_terminators(void)
{
    const char *variants[] = {
        "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\rPID|1||X\rOBR|1",
        "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\nPID|1||X\nOBR|1\n",
        "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\r\nPID|1||X\r\nOBR|1\r\n",
    };
    for (int i = 0; i < 3; i++) {
        hl7_message m;
        CHECK(hl7_parse(variants[i], strlen(variants[i]), &m) == HL7_OK);
        CHECK(m.count == 3);
    }
}

static void test_escapes_and_custom_encoding(void)
{
    const char *t = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\rNTE|1||a \\F\\ b \\S\\ c \\E\\ d \\X41\\";
    hl7_message m;
    CHECK(hl7_parse(t, strlen(t), &m) == HL7_OK);
    char buf[64];
    hl7_unescape(&m.enc, hl7_get(&m, hl7_find(&m, "NTE", NULL), 3, 0, 0, 0), buf, sizeof buf);
    CHECK(strcmp(buf, "a | b ^ c \\ d \\X41\\") == 0);

    const char *c = "MSH#*~\\&#A#B#C#D#20260101##ORU*R01#1#P#2.5.1\rPID#1##X1*Y*Z*AUTH";
    CHECK(hl7_parse(c, strlen(c), &m) == HL7_OK);
    CHECK_SPAN(hl7_get(&m, &m.segments[0], 9, 0, 2, 0), "R01");
    CHECK_SPAN(hl7_get(&m, hl7_find(&m, "PID", NULL), 3, 0, 4, 0), "AUTH");
}

static void test_repetitions_and_subcomponents(void)
{
    const char *t = "MSH|^~\\&|A|B|C|D|20260101||ORU^R01|1|P|2.5.1\rPID|1||ID1^^^A~ID2^^^B&ISO";
    hl7_message m;
    CHECK(hl7_parse(t, strlen(t), &m) == HL7_OK);
    const hl7_segment *pid = hl7_find(&m, "PID", NULL);
    CHECK_SPAN(hl7_get(&m, pid, 3, 1, 1, 0), "ID1");
    CHECK_SPAN(hl7_get(&m, pid, 3, 2, 1, 0), "ID2");
    CHECK_SPAN(hl7_get(&m, pid, 3, 2, 4, 1), "B");
    CHECK_SPAN(hl7_get(&m, pid, 3, 2, 4, 2), "ISO");
    CHECK_SPAN(hl7_get(&m, pid, 3, 3, 1, 0), "");
}

static void test_malformed(void)
{
    hl7_message m;
    CHECK(hl7_parse("", 0, &m) == HL7_ERR_EMPTY);
    CHECK(hl7_parse("   \r\n", 5, &m) == HL7_ERR_EMPTY);
    CHECK(hl7_parse("PID|1||X", 8, &m) == HL7_ERR_NO_MSH);
    CHECK(hl7_parse("MSH|", 4, &m) == HL7_ERR_NO_MSH);
    const char *bad = "MSH|^~\\&|A\rPIDX|1";
    CHECK(hl7_parse(bad, strlen(bad), &m) == HL7_ERR_BAD_SEGMENT_ID);
}

int main(int argc, char **argv)
{
    test_sample(argc > 1 ? argv[1] : "../gateway/samples/oru_r01_cbc_glucose.hl7");
    test_terminators();
    test_escapes_and_custom_encoding();
    test_repetitions_and_subcomponents();
    test_malformed();
    printf("%d/%d checks passed\n", checks - failures, checks);
    return failures ? 1 : 0;
}
