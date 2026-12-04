using System.Text.Json;
using Lyra.Infrastructure.Portal;
using Lyra.Tests.Infra;
using static Lyra.Tests.Infra.Cenario;

namespace Lyra.Tests;

[Collection(ColecaoApi.Nome)]
public sealed class ContaClienteTests(ApiFixture api)
{
    private static string NovoEmail() => $"conta-{Guid.NewGuid():N}"[..24] + "@teste.com.br";

    private string UltimoCodigo(string email)
    {
        var pedidos = api.Mensageria.Para(email);
        Assert.NotEmpty(pedidos);
        return pedidos[^1].Campo("assunto")[..6];
    }

    private sealed record Portal(Cenario C, string Endereco, Api Anonimo)
    {
        public string Rota(string resto = "") => $"/api/salao/publico/portal/{Endereco}{resto}";
    }

    private async Task<Portal> Ligar(Cenario? cenario = null)
    {
        var c = cenario ?? await Cenario.Criar(api);
        var endereco = $"teste-{c.EmpresaId}";
        Exigir(await c.Admin.Put("/api/salao/configuracao/portal", new
        {
            ativo = true,
            endereco,
            apresentacao = "Bem-vindo!",
            antecedenciaMinutos = 120,
            janelaDias = 60,
            limiteAbertos = 2,
            passoMinutos = 30,
            servicosOcultos = Array.Empty<int>(),
            profissionaisOcultos = Array.Empty<int>(),
            prazoAlteracaoHoras = 24,
            confirmarAutomatico = false,
        }), 200);
        return new Portal(c, endereco, new Api(c.Http, ""));
    }

    [Fato]
    public async Task Cadastra_com_codigo_e_entra_com_senha()
    {
        var anonimo = new Api(api.NovoHttp(), "");
        var email = NovoEmail();
        Exigir(await anonimo.Post("/api/salao/publico/conta/codigo", new { email }), 204);
        var sessao = Exigir(await anonimo.Post("/api/salao/publico/conta/cadastro", new
        {
            email,
            codigo = UltimoCodigo(email),
            senha = "senha-forte",
            nome = "Carla Hub",
        }), 200).Json;
        Assert.Equal(email, sessao.GetProperty("conta").Str("email"));
        Assert.Equal("Carla Hub", sessao.GetProperty("conta").Str("nome"));
        Assert.True(DateTime.Parse(sessao.Str("expira")).ToUniversalTime() <= DateTime.UtcNow.AddHours(72).AddMinutes(1));
        Assert.True(DateTime.Parse(sessao.Str("expira")).ToUniversalTime() > DateTime.UtcNow.AddHours(70));

        Assert.Equal(401, (await anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "errada" })).Codigo);

        var deNovo = Exigir(await anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "senha-forte" }), 200).Json;
        Assert.Equal(email, deNovo.GetProperty("conta").Str("email"));
    }

    [Fato]
    public async Task Conta_so_com_codigo_da_empresa_ainda_nao_entra_com_senha()
    {
        var p = await Ligar();
        var email = NovoEmail();
        Exigir(await p.Anonimo.Post(p.Rota("/codigo"), new { email }), 204);
        var sessao = Exigir(await p.Anonimo.Post(p.Rota("/entrar"), new { email, codigo = UltimoCodigo(email) }), 200).Json;
        var cliente = new Api(p.C.Http, sessao.Str("token"));

        Assert.Equal(401, (await p.Anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "qualquer" })).Codigo);

        Exigir(await cliente.Put("/api/salao/publico/conta/senha", new { senha = "agora-tem" }), 204);
        Exigir(await p.Anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "agora-tem" }), 200);
    }

    [Fato]
    public async Task Hub_entra_com_codigo_por_email()
    {
        var anonimo = new Api(api.NovoHttp(), "");
        var email = NovoEmail();
        Exigir(await anonimo.Post("/api/salao/publico/conta/codigo", new { email }), 204);
        var sessao = Exigir(await anonimo.Post("/api/salao/publico/conta/entrar-codigo", new
        {
            email,
            codigo = UltimoCodigo(email),
        }), 200).Json;
        Assert.Equal(email, sessao.GetProperty("conta").Str("email"));
        Assert.False(string.IsNullOrEmpty(sessao.Str("token")));
    }

    [Fato]
    public async Task Hub_atualiza_dados_e_senha()
    {
        var anonimo = new Api(api.NovoHttp(), "");
        var email = NovoEmail();
        Exigir(await anonimo.Post("/api/salao/publico/conta/codigo", new { email }), 204);
        var token = Exigir(await anonimo.Post("/api/salao/publico/conta/cadastro", new
        {
            email,
            codigo = UltimoCodigo(email),
            senha = "senha-antiga",
            nome = "Antes",
        }), 200).Json.Str("token");
        var cliente = new Api(api.NovoHttp(), token);

        var conta = Exigir(await cliente.Get("/api/salao/publico/conta"), 200).Json;
        Assert.Equal("Antes", conta.Str("nome"));

        var atualizada = Exigir(await cliente.Put("/api/salao/publico/conta", new { nome = "Depois", telefone = "11987654321" }), 200).Json;
        Assert.Equal("Depois", atualizada.Str("nome"));
        Assert.Equal("11987654321", atualizada.Str("telefone"));

        Exigir(await cliente.Put("/api/salao/publico/conta/senha", new { senha = "senha-nova1" }), 204);
        Exigir(await anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "senha-nova1" }), 200);
        Assert.Equal(401, (await anonimo.Post("/api/salao/publico/conta/entrar", new { email, senha = "senha-antiga" })).Codigo);
    }

    [Fato]
    public async Task Lista_so_portais_ativos_com_endereco()
    {
        var ligada = await Ligar();
        var desligada = await Cenario.Criar(api);
        Exigir(await desligada.Admin.Put("/api/salao/configuracao/portal", new
        {
            ativo = false,
            endereco = $"off-{desligada.EmpresaId}",
            apresentacao = (string?)null,
            antecedenciaMinutos = 120,
            janelaDias = 60,
            limiteAbertos = 2,
            passoMinutos = 30,
            servicosOcultos = Array.Empty<int>(),
            profissionaisOcultos = Array.Empty<int>(),
            prazoAlteracaoHoras = 24,
            confirmarAutomatico = false,
        }), 200);

        var lista = Exigir(await ligada.Anonimo.Get("/api/salao/publico/portais"), 200).Json;
        Assert.Equal(JsonValueKind.Array, lista.ValueKind);
        var enderecos = lista.EnumerateArray().Select(x => x.Str("endereco")).ToHashSet();
        Assert.Contains(ligada.Endereco, enderecos);
        Assert.DoesNotContain($"off-{desligada.EmpresaId}", enderecos);
    }

    [Fato]
    public async Task Endereco_empresas_e_reservado()
    {
        var c = await Cenario.Criar(api);
        var r = await c.Admin.Put("/api/salao/configuracao/portal", new
        {
            ativo = true,
            endereco = "empresas",
            apresentacao = (string?)null,
            antecedenciaMinutos = 120,
            janelaDias = 60,
            limiteAbertos = 2,
            passoMinutos = 30,
            servicosOcultos = Array.Empty<int>(),
            profissionaisOcultos = Array.Empty<int>(),
            prazoAlteracaoHoras = 24,
            confirmarAutomatico = false,
        });
        Assert.Equal(400, r.Codigo);
        Assert.Contains("reservado", r.Mensagem);
    }
}
