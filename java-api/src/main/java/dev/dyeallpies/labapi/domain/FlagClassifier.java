package dev.dyeallpies.labapi.domain;

import java.math.BigDecimal;

/** Maps a value and a reference range to the result flag. A null bound is unbounded. */
public final class FlagClassifier {
    static final String LOW = "L", HIGH = "H";
    static final String NORMAL = "N";

    private FlagClassifier() {
    }

    public static String classify(BigDecimal value, BigDecimal low, BigDecimal high) {
        if (low != null && value.compareTo(low) < 0) return LOW;
        if (high != null && value.compareTo(high) > 0) return HIGH;
        return NORMAL;
    }
}
