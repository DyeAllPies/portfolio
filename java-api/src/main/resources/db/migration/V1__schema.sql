CREATE TABLE patient (
    id          bigserial PRIMARY KEY,
    mrn         varchar(32)  NOT NULL UNIQUE,
    family_name varchar(100) NOT NULL,
    given_name  varchar(100) NOT NULL,
    birth_date  date
);

CREATE TABLE analyte (
    id          bigserial PRIMARY KEY,
    loinc_code  varchar(16)  NOT NULL UNIQUE,
    name        varchar(200) NOT NULL,
    unit        varchar(32),
    ref_low     numeric,
    ref_high    numeric
);

CREATE TABLE lab_result (
    id          bigserial PRIMARY KEY,
    patient_id  bigint      NOT NULL REFERENCES patient (id),
    analyte_id  bigint      NOT NULL REFERENCES analyte (id),
    value       numeric     NOT NULL,
    flag        char(1)     NOT NULL CHECK (flag IN ('L', 'N', 'H')),
    observed_at timestamptz NOT NULL
);

-- Serves the abnormal-rate aggregate: group by analyte, count by flag.
CREATE INDEX idx_lab_result_analyte_flag ON lab_result (analyte_id, flag);
-- Serves "latest result per patient and analyte" and one patient's history, newest first.
CREATE INDEX idx_lab_result_patient_analyte_observed ON lab_result (patient_id, analyte_id, observed_at DESC);
