package dev.dyeallpies.labapi.repo;

import dev.dyeallpies.labapi.domain.Patient;
import java.util.Optional;
import org.springframework.data.jpa.repository.JpaRepository;

public interface PatientRepository extends JpaRepository<Patient, Long> {
    boolean existsByMrn(String mrn);

    Optional<Patient> findByMrn(String mrn);
}
