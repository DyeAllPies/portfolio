# billing

## What it does

One order of the 400 in `analytics/results.csv` becomes one TISS SP/SADT guide (`mensagemTISS`, `ENVIO_LOTE_GUIAS`). Each test is coded with its TUSS procedure code, and each guide is validated against the ANS XSD before it is written.

**All beneficiary, provider and health-plan data is synthetic and visibly fake: names read `SINTETICO`, and numbers are zeros or derived from the synthetic patient id.**

## Run it

From `billing/`:

```sh
dotnet run --project src/Billing -- --orders ../analytics/results.csv --out out
# 400 orders, 400 guides written, 0 rejected
```

A rejected order adds one line, `REJECTED <orderId>: <reason>`, after the count line.

Exit codes:

- `0`: every guide was written.
- `1`: some orders were rejected.
- `2`: usage or file error.

Options:

- `--orders <csv>`: the results export to read.
- `--out <dir>`: the directory the guides are written to.
- `--tuss <csv>`: the LOINC to TUSS map (default `data/tuss-map.csv`).
- `--schema <dir>`: the directory of ANS XSD files (default: the copy in `schema/`).

## Sources and versions

| Item | Value |
|---|---|
| TISS version | `04.03.00` (the main schema is `tissV4_03_00.xsd`, whose own header comment names TISS 4.03.00) |
| XSD source | `https://www.gov.br/ans/pt-br/assuntos/prestadores/padrao-para-troca-de-informacao-de-saude-suplementar-2013-tiss/PadroTISSComunicao_202511.zip`, the seven `.xsd` files of the "Padrao TISS Comunicacao 040300" folder (`xmldsig-core-schema.xsd` included; the `.wsdl` files and the Monitoramento folder are left out) |
| TUSS source | `https://www.ans.gov.br/arquivos/extras/tiss/Padrao_TISS_Representacao_de_Conceitos_em_Saude_202611.zip` |
| TUSS terminology table version | `202611`, table 22 (procedures, `codigoTabela` 22) |
| Licence | ANS publishes the site content under Creative Commons Atribuicao-SemDerivacoes 3.0 (CC BY-ND 3.0, https://creativecommons.org/licenses/by-nd/3.0/deed.pt_BR); the schema files are copied unchanged and attributed to ANS (Agencia Nacional de Saude Suplementar). |

Each file in `schema/` has the same sha256 as in the archive.

## Where the guide departs from the issue

The guide follows the XSD where the issue text differs:

- There is no `nomeBeneficiario` in `dadosBeneficiario`.
- Both `dataSolicitacao` and `dataExecucao` are present. They are taken from the collection time, so the output is reproducible.
- `tipoAtendimento` is `13` (exames).

The hash in `epilogo/hash` is MD5, lowercase hex, over the concatenated values of every leaf element of the message in document order, the `epilogo` excluded, encoded ISO-8859-1. An order id that is not a plain file name is rejected, so nothing is written outside `--out`.

## What it does not do

- It uses no real beneficiary, provider or operator.
- It is not a billing system.
- It applies no operator-specific rules beyond the national standard.
- Amounts are a fixed 10.00 per procedure, a placeholder and not a price list.
- The hash is the rule above as implemented here. It is not checked against an operator's.
- The map holds only 2 TUSS codes for 4 LOINC codes, because the export holds only CBC (LOINC 718-7, 6690-2, 777-3, TUSS 40304361) and glucose (LOINC 2345-7, TUSS 40302040). Any other LOINC code is rejected with its code named.

## Tests

```sh
dotnet test -c Debug --nologo
```

21 xUnit tests cover the code mapping, the built guides, the hash, a guide the XSD rejects and the command's exit codes.
