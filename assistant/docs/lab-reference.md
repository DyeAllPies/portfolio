# Lab reference notes (demo)

General background for the demo assistant, written for this project. These notes
are not medical advice and do not replace the reference ranges a laboratory
reports with each result: a result's own range always takes precedence.

## Hemoglobin

Hemoglobin (LOINC 718-7) is the oxygen-carrying protein in red blood cells,
reported in g/dL. A result below the laboratory's reference range is flagged
low (L). A low hemoglobin is the defining finding of anemia; common causes
include iron deficiency, blood loss and chronic disease. Reference ranges
differ by sex and age, and adult women usually have a lower range than adult
men.

## Leukocytes (white blood cell count)

The leukocyte count (LOINC 6690-2) is the number of white blood cells per
volume of blood, reported in 10*3/uL (thousands per microliter). White blood
cells fight infection. A high count can accompany infection or inflammation,
and a low count can follow some medications or bone marrow problems.

## Platelets

The platelet count (LOINC 777-3) is reported in 10*3/uL. Platelets help blood
clot. A count above the reference range is flagged high (H) and is called
thrombocytosis; a mildly raised count is often reactive, for example after
infection, inflammation or iron deficiency. A count below the range is called
thrombocytopenia.

## Glucose

Serum or plasma glucose (LOINC 2345-7) is reported in mg/dL. On a fasting
sample, results of 70 to 99 mg/dL are in the usual adult reference range. A
fasting glucose of 100 to 125 mg/dL is in the range described as impaired
fasting glucose, and 126 mg/dL or higher on repeated testing is one of the
criteria for diagnosing diabetes.

## Result flags and status

Each result can carry an interpretation flag: N normal, L low, H high, LL and HH
critically low or high, A abnormal. A result status of "final" means the
laboratory has verified and released the result; "preliminary" results may
still change, and "corrected" replaces a result released earlier.
