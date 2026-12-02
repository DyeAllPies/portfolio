CC ?= cc
CFLAGS ?= -std=c99 -Wall -Wextra -Wpedantic -Werror -O2
SAMPLE ?= ../gateway/samples/oru_r01_cbc_glucose.hl7

.PHONY: test asan bench clean
test: test_hl7
	./test_hl7 $(SAMPLE)
test_hl7: test_hl7.c hl7.c hl7.h
	$(CC) $(CFLAGS) -o $@ test_hl7.c hl7.c
# AddressSanitizer + UndefinedBehaviorSanitizer run of the same tests (Linux/macOS).
asan: test_hl7.c hl7.c hl7.h
	$(CC) -std=c99 -g -O1 -fsanitize=address,undefined -fno-omit-frame-pointer -o test_hl7_asan test_hl7.c hl7.c
	./test_hl7_asan $(SAMPLE)
bench: bench.c hl7.c hl7.h
	$(CC) $(CFLAGS) -std=c11 -o $@ bench.c hl7.c
	./bench $(SAMPLE) 1000000
clean:
	rm -f test_hl7 test_hl7_asan bench *.exe
