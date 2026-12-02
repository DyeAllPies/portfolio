using System.Globalization;
using System.Xml.Linq;
using Billing.Orders;
using Billing.Tuss;

namespace Billing.Tiss;

public static class GuideBuilder
{
    public static readonly XNamespace Ans = "http://www.ans.gov.br/padroes/tiss/schemas";

    private const string UnitValue = "10.00";

    private static XElement E(string name, params object?[] content) => new(Ans + name, content);

    private static string Digits(string s)
    {
        var d = new string(s.Where(char.IsAsciiDigit).ToArray());
        return d.Length == 0 ? "0" : (d.Length > 12 ? d[^12..] : d);
    }

    public static XDocument Build(LabOrder order, IReadOnlyList<TussProcedure> procedures, TussMap map)
    {
        var inv = CultureInfo.InvariantCulture;
        var who = SyntheticParties.ForPatient(order.PatientId);
        var lab = SyntheticParties.Lab;
        var payer = SyntheticParties.Payer;
        var date = order.CollectedAt.ToString("yyyy-MM-dd", inv);
        var time = order.CollectedAt.ToString("HH:mm:ss", inv);
        var number = Digits(order.OrderId);

        var total = (decimal.Parse(UnitValue, inv) * procedures.Count).ToString("F2", inv);

        var items = new List<XElement>();
        var seq = 0;
        foreach (var p in procedures)
        {
            seq++;
            items.Add(E("procedimentoExecutado",
                E("sequencialItem", seq.ToString(inv)),
                E("dataExecucao", date),
                E("procedimento",
                    E("codigoTabela", "22"),
                    E("codigoProcedimento", p.Code),
                    E("descricaoProcedimento", p.Description)),
                E("quantidadeExecutada", "1"),
                E("reducaoAcrescimo", "1.00"),
                E("valorUnitario", UnitValue),
                E("valorTotal", UnitValue)));
        }

        var guide = E("guiaSP-SADT",
            E("cabecalhoGuia",
                E("registroANS", payer.AnsRegistry),
                E("numeroGuiaPrestador", order.OrderId)),
            E("dadosBeneficiario",
                E("numeroCarteira", who.CardNumber),
                E("atendimentoRN", "N")),
            E("dadosSolicitante",
                E("contratadoSolicitante", E("codigoPrestadorNaOperadora", lab.ProviderCode)),
                E("nomeContratadoSolicitante", lab.Name),
                E("profissionalSolicitante",
                    E("nomeProfissional", "PROFISSIONAL SINTETICO"),
                    E("conselhoProfissional", "06"),
                    E("numeroConselhoProfissional", "0000000"),
                    E("UF", "35"),
                    E("CBOS", "225125"))),
            E("dadosSolicitacao",
                E("dataSolicitacao", date),
                E("caraterAtendimento", "1")),
            E("dadosExecutante",
                E("contratadoExecutante", E("codigoPrestadorNaOperadora", lab.ProviderCode)),
                E("CNES", lab.Cnes)),
            E("dadosAtendimento",
                E("tipoAtendimento", "13"),
                E("indicacaoAcidente", "9"),
                E("regimeAtendimento", "01")),
            E("procedimentosExecutados", items),
            E("valorTotal",
                E("valorProcedimentos", total),
                E("valorTotalGeral", total)));

        var message = E("mensagemTISS",
            new XAttribute(XNamespace.Xmlns + "ans", Ans.NamespaceName),
            E("cabecalho",
                E("identificacaoTransacao",
                    E("tipoTransacao", "ENVIO_LOTE_GUIAS"),
                    E("sequencialTransacao", number),
                    E("dataRegistroTransacao", date),
                    E("horaRegistroTransacao", time)),
                E("origem", E("identificacaoPrestador", E("codigoPrestadorNaOperadora", lab.ProviderCode))),
                E("destino", E("registroANS", payer.AnsRegistry)),
                E("Padrao", "4.03.00")),
            E("prestadorParaOperadora",
                E("loteGuias",
                    E("numeroLote", number),
                    E("guiasTISS", guide))),
            E("epilogo", E("hash", "")));

        message.Descendants(Ans + "hash").Single().Value = TissHash.Compute(message);
        return new XDocument(new XDeclaration("1.0", "ISO-8859-1", null), message);
    }
}
