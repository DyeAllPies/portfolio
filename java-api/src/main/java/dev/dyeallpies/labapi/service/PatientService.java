package dev.dyeallpies.labapi.service;

import dev.dyeallpies.labapi.domain.Patient;
import dev.dyeallpies.labapi.repo.LabResultRepository;
import dev.dyeallpies.labapi.repo.PatientRepository;
import dev.dyeallpies.labapi.service.Requests.PatientRequest;
import dev.dyeallpies.labapi.service.Views.PatientView;
import java.util.List;
import org.springframework.data.domain.Sort;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

@Service
@Transactional(readOnly = true)
public class PatientService {
    private final PatientRepository patients;
    private final LabResultRepository results;

    public PatientService(PatientRepository patients, LabResultRepository results) {
        this.patients = patients;
        this.results = results;
    }

    public List<PatientView> list() {
        return patients.findAll(Sort.by("id")).stream().map(PatientService::view).toList();
    }

    public PatientView get(Long id) {
        return view(find(id));
    }

    @Transactional
    public PatientView create(PatientRequest request) {
        if (patients.existsByMrn(request.mrn())) {
            throw new ConflictException("a patient with mrn " + request.mrn() + " already exists");
        }
        return view(patients.save(new Patient(request.mrn(), request.familyName(), request.givenName(),
                request.birthDate())));
    }

    @Transactional
    public PatientView update(Long id, PatientRequest request) {
        Patient p = find(id);
        patients.findByMrn(request.mrn()).filter(other -> !other.getId().equals(id)).ifPresent(other -> {
            throw new ConflictException("a patient with mrn " + request.mrn() + " already exists");
        });
        p.setMrn(request.mrn());
        p.setFamilyName(request.familyName());
        p.setGivenName(request.givenName());
        p.setBirthDate(request.birthDate());
        return view(p);
    }

    @Transactional
    public void delete(Long id) {
        Patient p = find(id);
        if (results.existsByPatientId(id)) {
            throw new ConflictException("patient " + id + " has results; delete them first");
        }
        patients.delete(p);
    }

    private Patient find(Long id) {
        return patients.findById(id).orElseThrow(() -> new NotFoundException("patient " + id + " not found"));
    }

    private static PatientView view(Patient p) {
        return new PatientView(p.getId(), p.getMrn(), p.getFamilyName(), p.getGivenName(), p.getBirthDate());
    }
}
