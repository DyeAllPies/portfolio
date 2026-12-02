/* (C11, for timespec_get; hl7.c itself is C99.) Throughput of hl7.c on the sample message. The workload matches
 * gateway/bench: parse, then read MSH-10, PID-3.1, and OBX-3.1 and OBX-5
 * of every OBX. Usage: bench [sample] [iterations] */
#include "hl7.h"

#include <stdio.h>
#include <stdlib.h>
#include <time.h>

static double now_s(void)
{
    struct timespec ts;
    timespec_get(&ts, TIME_UTC);
    return (double)ts.tv_sec + (double)ts.tv_nsec / 1e9;
}

int main(int argc, char **argv)
{
    const char *path = argc > 1 ? argv[1] : "../gateway/samples/oru_r01_cbc_glucose.hl7";
    long iters = argc > 2 ? atol(argv[2]) : 1000000;

    FILE *f = fopen(path, "rb");
    if (!f) { perror(path); return 2; }
    static char text[1 << 16];
    size_t len = fread(text, 1, sizeof text, f);
    fclose(f);

    static hl7_message m;
    volatile size_t sink = 0;
    for (int warm = 0; warm < 2; warm++) {
        long n = warm ? iters : iters / 10;
        double t0 = now_s();
        for (long i = 0; i < n; i++) {
            if (hl7_parse(text, len, &m) != HL7_OK) return 1;
            sink += hl7_get(&m, &m.segments[0], 10, 0, 0, 0).len;
            sink += hl7_get(&m, hl7_find(&m, "PID", NULL), 3, 0, 1, 0).len;
            size_t at = 0;
            const hl7_segment *obx;
            while ((obx = hl7_find(&m, "OBX", &at)) != NULL) {
                sink += hl7_get(&m, obx, 3, 0, 1, 0).len;
                sink += hl7_get(&m, obx, 5, 0, 0, 0).len;
            }
        }
        double dt = now_s() - t0;
        if (warm)
            printf("c: %ld messages in %.3f s = %.0f msg/s (%.2f us/msg, %zu bytes each)\n",
                   n, dt, n / dt, dt / n * 1e6, len);
    }
    return sink == 0;
}
