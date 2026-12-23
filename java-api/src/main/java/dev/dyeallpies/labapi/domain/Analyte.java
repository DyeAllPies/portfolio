package dev.dyeallpies.labapi.domain;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import java.math.BigDecimal;

@Entity
@Table(name = "analyte")
public class Analyte {
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false, unique = true, length = 16)
    private String loincCode;

    @Column(nullable = false, length = 200)
    private String name;

    @Column(length = 32)
    private String unit;

    private BigDecimal refLow;

    private BigDecimal refHigh;

    protected Analyte() {
    }

    public Analyte(String loincCode, String name, String unit, BigDecimal refLow, BigDecimal refHigh) {
        this.loincCode = loincCode;
        this.name = name;
        this.unit = unit;
        this.refLow = refLow;
        this.refHigh = refHigh;
    }

    public Long getId() { return id; }
    public String getLoincCode() { return loincCode; }
    public String getName() { return name; }
    public String getUnit() { return unit; }
    public BigDecimal getRefLow() { return refLow; }
    public BigDecimal getRefHigh() { return refHigh; }
}
