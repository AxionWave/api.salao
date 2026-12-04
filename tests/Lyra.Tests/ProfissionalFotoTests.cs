using Lyra.Tests.Infra;
using static Lyra.Tests.Infra.Cenario;

namespace Lyra.Tests;

[Collection(ColecaoApi.Nome)]
public sealed class ProfissionalFotoTests(ApiFixture api)
{
    private const string TokenOk = "arq_AbCdEfGhIjKlMnOpQrStUvWx";

    [Fato]
    public async Task Salva_e_limpa_foto_token_e_portal_monta_url()
    {
        var c = await Criar(api);
        var obter = Exigir(await c.Admin.Get($"/api/salao/profissionais/{c.Ana}"), 200).Json;
        Assert.True(obter.TryGetProperty("fotoToken", out var sem) && sem.ValueKind is System.Text.Json.JsonValueKind.Null);

        var faixas = Enumerable.Range(1, 5)
            .SelectMany(d => new[] { Faixa(d, "09:00", "12:00"), Faixa(d, "13:00", "18:00") })
            .ToArray();
        Exigir(await c.Admin.Put($"/api/salao/profissionais/{c.Ana}", new
        {
            nome = "Ana",
            pessoaId = obter.Int("pessoaId"),
            cor = obter.Str("cor"),
            fotoToken = TokenOk,
            ativo = true,
            disponibilidades = faixas,
        }), 200);

        var comFoto = Exigir(await c.Admin.Get($"/api/salao/profissionais/{c.Ana}"), 200).Json;
        Assert.Equal(TokenOk, comFoto.Str("fotoToken"));

        var endereco = $"foto-{c.EmpresaId}";
        Exigir(await c.Admin.Put("/api/salao/configuracao/portal", new
        {
            ativo = true,
            endereco,
            apresentacao = "Oi",
            antecedenciaMinutos = 120,
            janelaDias = 30,
            limiteAbertos = 2,
            passoMinutos = 30,
            servicosOcultos = Array.Empty<int>(),
            profissionaisOcultos = new[] { c.Bruno },
            prazoAlteracaoHoras = 24,
            confirmarAutomatico = false,
        }), 200);

        var pagina = Exigir(await new Api(c.Http, "").Get($"/api/salao/publico/portal/{endereco}"), 200).Json;
        var ana = pagina.GetProperty("profissionais").EnumerateArray().Single(p => p.Int("id") == c.Ana);
        Assert.Equal($"{ApiFixture.UrlArquivos}/api/arquivos/publico/{TokenOk}", ana.Str("fotoUrl"));

        Exigir(await c.Admin.Put($"/api/salao/profissionais/{c.Ana}", new
        {
            nome = "Ana",
            pessoaId = obter.Int("pessoaId"),
            cor = obter.Str("cor"),
            fotoToken = (string?)null,
            ativo = true,
            disponibilidades = faixas,
        }), 200);
        var limpo = Exigir(await c.Admin.Get($"/api/salao/profissionais/{c.Ana}"), 200).Json;
        Assert.True(limpo.TryGetProperty("fotoToken", out var nulo) && nulo.ValueKind is System.Text.Json.JsonValueKind.Null);

        var pagina2 = Exigir(await new Api(c.Http, "").Get($"/api/salao/publico/portal/{endereco}"), 200).Json;
        var ana2 = pagina2.GetProperty("profissionais").EnumerateArray().Single(p => p.Int("id") == c.Ana);
        Assert.True(ana2.TryGetProperty("fotoUrl", out var url) && url.ValueKind is System.Text.Json.JsonValueKind.Null);
    }

    [Fato]
    public async Task Token_invalido_e_rejeitado()
    {
        var c = await Criar(api);
        var obter = Exigir(await c.Admin.Get($"/api/salao/profissionais/{c.Bruno}"), 200).Json;
        var faixas = Enumerable.Range(1, 6).Select(d => Faixa(d, "08:00", "17:00")).ToArray();
        var ruim = await c.Admin.Put($"/api/salao/profissionais/{c.Bruno}", new
        {
            nome = "Bruno",
            pessoaId = obter.Int("pessoaId"),
            cor = obter.Str("cor"),
            fotoToken = "nao-e-token",
            ativo = true,
            disponibilidades = faixas,
        });
        Assert.Equal(400, ruim.Codigo);
        Assert.Contains("Token de arquivo", ruim.Mensagem);
    }
}
