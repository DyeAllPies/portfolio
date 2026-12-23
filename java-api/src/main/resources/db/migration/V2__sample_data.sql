-- Synthetic sample data only: no real person, no real result.
INSERT INTO patient (mrn, family_name, given_name, birth_date) VALUES
    ('SYNTHMRN-SYN000123', 'TESTPATIENT', 'ALPHA',   '1985-04-12'),
    ('SYNTHMRN-SYN000456', 'TESTPATIENT', 'BETA',    '1972-09-30'),
    ('SYNTHMRN-SYN000789', 'TESTPATIENT', 'GAMMA',   '1999-01-08'),
    ('SYNTHMRN-SYN001001', 'TESTPATIENT', 'DELTA',   '1960-12-25'),
    ('SYNTHMRN-SYN001002', 'TESTPATIENT', 'EPSILON', '2001-06-17');

INSERT INTO analyte (loinc_code, name, unit, ref_low, ref_high) VALUES
    ('718-7',  'Hemoglobin [Mass/volume] in Blood',                  'g/dL',    12.0, 15.5),
    ('777-3',  'Platelets [#/volume] in Blood by Automated count',   '10*3/uL', 150,  450),
    ('2345-7', 'Glucose [Mass/volume] in Serum or Plasma',           'mg/dL',   70,   99),
    ('6690-2', 'Leukocytes [#/volume] in Blood by Automated count',  '10*3/uL', 4.5,  11.0);

-- The flag is derived from the analyte's reference range, the rule the API applies on insert:
-- below ref_low is L, above ref_high is H, the bounds themselves are N.
INSERT INTO lab_result (patient_id, analyte_id, value, flag, observed_at)
SELECT p.id, a.id, v.value,
       CASE WHEN v.value < a.ref_low THEN 'L' WHEN v.value > a.ref_high THEN 'H' ELSE 'N' END,
       v.observed_at::timestamptz
FROM (VALUES
    ('SYNTHMRN-SYN000123', '718-7',  10.9, '2026-11-30 12:00:00+00'),
    ('SYNTHMRN-SYN000123', '718-7',  11.8, '2026-09-15 12:00:00+00'),
    ('SYNTHMRN-SYN000123', '718-7',  13.2, '2026-06-10 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '718-7',   9.8, '2026-11-20 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '718-7',  12.0, '2026-08-02 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '718-7',  14.1, '2026-05-05 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '718-7',  15.9, '2026-10-10 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '718-7',  13.5, '2026-07-07 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '718-7',  12.7, '2026-10-01 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '718-7',  16.2, '2026-03-03 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '718-7',  11.2, '2026-12-01 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '718-7',  13.0, '2026-04-04 12:00:00+00'),

    ('SYNTHMRN-SYN000123', '777-3',  452,  '2026-11-30 12:00:00+00'),
    ('SYNTHMRN-SYN000123', '777-3',  310,  '2026-09-15 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '777-3',  455,  '2026-11-20 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '777-3',  148,  '2026-08-02 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '777-3',  220,  '2026-10-10 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '777-3',  450,  '2026-07-07 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '777-3',  180,  '2026-10-01 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '777-3',  150,  '2026-03-03 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '777-3',  390,  '2026-12-01 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '777-3',  120,  '2026-04-04 12:00:00+00'),

    ('SYNTHMRN-SYN000123', '2345-7',  98,  '2026-11-30 12:00:00+00'),
    ('SYNTHMRN-SYN000123', '2345-7', 105,  '2026-06-09 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '2345-7', 112,  '2026-11-20 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '2345-7',  99,  '2026-08-02 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '2345-7',  88,  '2026-10-10 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '2345-7',  69,  '2026-07-07 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '2345-7',  95,  '2026-10-01 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '2345-7',  70,  '2026-03-03 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '2345-7', 101,  '2026-12-01 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '2345-7',  92,  '2026-04-04 12:00:00+00'),

    ('SYNTHMRN-SYN000123', '6690-2',  7.2, '2026-11-30 12:00:00+00'),
    ('SYNTHMRN-SYN000123', '6690-2',  6.8, '2026-09-15 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '6690-2', 12.4, '2026-11-20 12:00:00+00'),
    ('SYNTHMRN-SYN000456', '6690-2',  4.5, '2026-08-02 12:00:00+00'),
    ('SYNTHMRN-SYN000789', '6690-2',  5.9, '2026-10-10 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '6690-2',  3.9, '2026-10-01 12:00:00+00'),
    ('SYNTHMRN-SYN001001', '6690-2',  7.7, '2026-03-03 12:00:00+00'),
    ('SYNTHMRN-SYN001002', '6690-2',  8.1, '2026-12-01 12:00:00+00')
) AS v (mrn, loinc, value, observed_at)
JOIN patient p ON p.mrn = v.mrn
JOIN analyte a ON a.loinc_code = v.loinc;
