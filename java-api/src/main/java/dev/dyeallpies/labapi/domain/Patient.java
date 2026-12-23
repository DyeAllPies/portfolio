package dev.dyeallpies.labapi.domain;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import java.time.LocalDate;

@Entity
@Table(name = "patient")
public class Patient {
    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false, unique = true, length = 32)
    private String mrn;

    @Column(nullable = false, length = 100)
    private String familyName;

    @Column(nullable = false, length = 100)
    private String givenName;

    private LocalDate birthDate;

    protected Patient() {
    }

    public Patient(String mrn, String familyName, String givenName, LocalDate birthDate) {
        this.mrn = mrn;
        this.familyName = familyName;
        this.givenName = givenName;
        this.birthDate = birthDate;
    }

    public Long getId() { return id; }
    public String getMrn() { return mrn; }
    public String getFamilyName() { return familyName; }
    public String getGivenName() { return givenName; }
    public LocalDate getBirthDate() { return birthDate; }

    public void setMrn(String mrn) { this.mrn = mrn; }
    public void setFamilyName(String familyName) { this.familyName = familyName; }
    public void setGivenName(String givenName) { this.givenName = givenName; }
    public void setBirthDate(LocalDate birthDate) { this.birthDate = birthDate; }
}
