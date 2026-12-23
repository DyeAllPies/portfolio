package dev.dyeallpies.labapi.domain;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.FetchType;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.JoinColumn;
import jakarta.persistence.ManyToOne;
import jakarta.persistence.Table;
import java.math.BigDecimal;
import java.time.Instant;
import org.hibernate.annotations.JdbcTypeCode;
import org.hibernate.type.SqlTypes;

@Entity
@Table(name = "lab_result")
public class LabResult {
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "patient_id")
    private Patient patient;

    @ManyToOne(fetch = FetchType.LAZY, optional = false)
    @JoinColumn(name = "analyte_id")
    private Analyte analyte;

    @Column(name = "value", nullable = false)
    private BigDecimal value;

    // The column is char(1); without this Hibernate expects varchar and refuses to validate.
    @JdbcTypeCode(SqlTypes.CHAR)
    @Column(nullable = false, length = 1)
    private String flag;

    @Column(nullable = false)
    private Instant observedAt;

    protected LabResult() {
    }

    public LabResult(Patient patient, Analyte analyte, BigDecimal value, String flag, Instant observedAt) {
        this.patient = patient;
        this.analyte = analyte;
        this.value = value;
        this.flag = flag;
        this.observedAt = observedAt;
    }

    public Long getId() { return id; }
    public Patient getPatient() { return patient; }
    public Analyte getAnalyte() { return analyte; }
    public BigDecimal getValue() { return value; }
    public String getFlag() { return flag; }
    public Instant getObservedAt() { return observedAt; }
}
