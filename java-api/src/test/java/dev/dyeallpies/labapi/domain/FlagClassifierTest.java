package dev.dyeallpies.labapi.domain;

import static org.assertj.core.api.Assertions.assertThat;

import java.math.BigDecimal;
import org.junit.jupiter.api.Test;

class FlagClassifierTest {
    private static final BigDecimal LOW = new BigDecimal("12.0");
    private static final BigDecimal HIGH = new BigDecimal("15.5");

    private static String classify(String value, BigDecimal low, BigDecimal high) {
        return FlagClassifier.classify(new BigDecimal(value), low, high);
    }

    @Test
    void belowRangeIsLow() {
        assertThat(classify("11.9", LOW, HIGH)).isEqualTo("L");
    }

    @Test
    void atLowBoundaryIsNormal() {
        assertThat(classify("12.0", LOW, HIGH)).isEqualTo("N");
        // 12 and 12.0 are the same value to a reference range.
        assertThat(classify("12", LOW, HIGH)).isEqualTo("N");
    }

    @Test
    void insideRangeIsNormal() {
        assertThat(classify("13.7", LOW, HIGH)).isEqualTo("N");
    }

    @Test
    void atHighBoundaryIsNormal() {
        assertThat(classify("15.5", LOW, HIGH)).isEqualTo("N");
    }

    @Test
    void aboveRangeIsHigh() {
        assertThat(classify("15.6", LOW, HIGH)).isEqualTo("H");
    }

    @Test
    void nullBoundsAreUnbounded() {
        assertThat(classify("-1000", null, HIGH)).isEqualTo("N");
        assertThat(classify("1000", LOW, null)).isEqualTo("N");
        assertThat(classify("5", null, null)).isEqualTo("N");
        assertThat(classify("20", null, HIGH)).isEqualTo("H");
        assertThat(classify("1", LOW, null)).isEqualTo("L");
    }
}
