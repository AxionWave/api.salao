using System.Net.Mail;
using System.Security.Cryptography;
using Lyra.Application.Portal;
using Lyra.Infrastructure.Notificacoes;
using Lyra.Infrastructure.Persistence;
using Lyra.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lyra.Infrastructure.Portal;

/// <summary>
/// Conta do cliente fora da página de uma empresa: cadastro com senha, login e lista de portais.
/// O código por e-mail da página da empresa continua no <see cref="PortalService"/>.
/// </summary>
public sealed class ContaClienteService(
    LyraDbContext db,
    EmailCodigoAcesso emailCodigo,
    ChaveCodigos chave,
    ITokensCliente tokens,
    LeitorEmpresa empresas) : IContaClienteService
{
    public const int ValidadeCodigoMinutos = 10;
    public const int MaxTentativas = 5;
    public const int MaxCodigosPorEmailHora = 5;
    public const int MaxCodigosPorIpHora = 30;
    public const int SenhaMinima = 8;
    /// <summary>Código pedido pelo hub (cadastro), sem empresa: o e-mail sai como Lyra.</summary>
    public const int EmpresaHub = 0;

    private static readonly TimeSpan IntervaloMinimo = TimeSpan.FromSeconds(30);
    private static readonly PasswordHasher<ContaCliente> Senhas = new();

    public async Task PedirCodigoAsync(string? email, string? ip, CancellationToken ct)
    {
        var destino = NormalizarEmail(email);
        var agora = DateTime.UtcNow;
        var umaHora = agora.AddHours(-1);

        var recentes = await db.CodigosAcesso.AsNoTracking()
            .Where(x => x.Email == destino && x.EmpresaId == EmpresaHub && x.DataCriacao > umaHora)
            .Select(x => x.DataCriacao)
            .ToListAsync(ct);
        if (recentes.Count >= MaxCodigosPorEmailHora)
        {
            throw new LimiteExcedidoException("Muitos códigos pedidos para este e-mail. Tente de novo daqui a pouco.");
        }
        if (recentes.Count > 0 && recentes.Max() > agora - IntervaloMinimo)
        {
            throw new LimiteExcedidoException("Aguarde alguns segundos antes de pedir outro código.");
        }
        if (ip is not null
            && await db.CodigosAcesso.CountAsync(x => x.Ip == ip && x.DataCriacao > umaHora, ct) >= MaxCodigosPorIpHora)
        {
            throw new LimiteExcedidoException("Muitos códigos pedidos. Tente de novo daqui a pouco.");
        }

        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var registro = new CodigoAcesso
        {
            Email = destino,
            EmpresaId = EmpresaHub,
            CodigoHash = chave.Hash(destino, codigo),
            Expira = agora.AddMinutes(ValidadeCodigoMinutos),
            Ip = ip,
            DataCriacao = agora,
        };
        db.CodigosAcesso.Add(registro);
        await db.SaveChangesAsync(ct);
        await emailCodigo.EnviarAsync(registro.Id, destino, codigo, EmpresaHub, ValidadeCodigoMinutos, ct);
    }

    public async Task<SessaoClienteDto> CadastrarAsync(CadastrarContaRequest request, CancellationToken ct)
    {
        var destino = NormalizarEmail(request.Email);
        ExigirSenha(request.Senha);
        await ConsumirCodigoAsync(destino, request.Codigo, ct);

        var agora = DateTime.UtcNow;
        var conta = await db.ContasCliente.FirstOrDefaultAsync(x => x.Email == destino, ct);
        if (conta is null)
        {
            conta = new ContaCliente { Email = destino, DataCriacao = agora };
            db.ContasCliente.Add(conta);
        }

        var nome = (request.Nome ?? conta.Nome ?? "").Trim();
        if (nome.Length is > 0 and < 2) throw new ArgumentException("Informe seu nome (de 2 a 120 letras).");
        if (nome.Length > 120) throw new ArgumentException("Informe seu nome (de 2 a 120 letras).");
        if (nome.Length >= 2) conta.Nome = nome;

        conta.SenhaHash = Senhas.HashPassword(conta, request.Senha);
        conta.UltimoAcesso = agora;
        await db.SaveChangesAsync(ct);

        var (token, expira) = tokens.Emitir(conta.Id, conta.Email);
        return new SessaoClienteDto(token, expira, new ContaClienteDto(conta.Email, conta.Nome, conta.Telefone));
    }

    public async Task<SessaoClienteDto> EntrarComSenhaAsync(EntrarSenhaRequest request, CancellationToken ct)
    {
        var destino = NormalizarEmail(request.Email);
        var conta = await db.ContasCliente.FirstOrDefaultAsync(x => x.Email == destino, ct);
        if (conta?.SenhaHash is null
            || Senhas.VerifyHashedPassword(conta, conta.SenhaHash, request.Senha ?? "")
                == PasswordVerificationResult.Failed)
        {
            throw new UnauthorizedAccessException(
                conta?.SenhaHash is null
                    ? "Esta conta ainda não tem senha. Entre com o código por e-mail ou cadastre uma senha."
                    : "E-mail ou senha incorretos.");
        }

        conta.UltimoAcesso = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var (token, expira) = tokens.Emitir(conta.Id, conta.Email);
        return new SessaoClienteDto(token, expira, new ContaClienteDto(conta.Email, conta.Nome, conta.Telefone));
    }

    public async Task<SessaoClienteDto> EntrarComCodigoAsync(EntrarCodigoContaRequest request, CancellationToken ct)
    {
        var destino = NormalizarEmail(request.Email);
        await ConsumirCodigoAsync(destino, request.Codigo, ct);

        var agora = DateTime.UtcNow;
        var conta = await db.ContasCliente.FirstOrDefaultAsync(x => x.Email == destino, ct);
        if (conta is null)
        {
            conta = new ContaCliente { Email = destino, DataCriacao = agora };
            db.ContasCliente.Add(conta);
        }
        conta.UltimoAcesso = agora;
        await db.SaveChangesAsync(ct);

        var (token, expira) = tokens.Emitir(conta.Id, conta.Email);
        return new SessaoClienteDto(token, expira, new ContaClienteDto(conta.Email, conta.Nome, conta.Telefone));
    }

    public async Task<ContaClienteDto> ObterContaAsync(int contaId, CancellationToken ct)
    {
        var conta = await db.ContasCliente.AsNoTracking().FirstOrDefaultAsync(x => x.Id == contaId, ct)
            ?? throw new KeyNotFoundException("Conta não encontrada. Entre de novo.");
        return new ContaClienteDto(conta.Email, conta.Nome, conta.Telefone);
    }

    public async Task<ContaClienteDto> AtualizarContaAsync(int contaId, AtualizarContaRequest request, CancellationToken ct)
    {
        var conta = await db.ContasCliente.FirstOrDefaultAsync(x => x.Id == contaId, ct)
            ?? throw new KeyNotFoundException("Conta não encontrada. Entre de novo.");
        var nome = (request.Nome ?? "").Trim();
        if (nome.Length is < 2 or > 120) throw new ArgumentException("Informe seu nome (de 2 a 120 letras).");
        var telefone = new string((request.Telefone ?? "").Where(char.IsAsciiDigit).ToArray());
        if (telefone.Length is < 10 or > 15) throw new ArgumentException("Informe o telefone com DDD.");
        conta.Nome = nome;
        conta.Telefone = telefone;
        await db.SaveChangesAsync(ct);
        return new ContaClienteDto(conta.Email, conta.Nome, conta.Telefone);
    }

    public async Task DefinirSenhaAsync(int contaId, DefinirSenhaRequest request, CancellationToken ct)
    {
        ExigirSenha(request.Senha);
        var conta = await db.ContasCliente.FirstOrDefaultAsync(x => x.Id == contaId, ct)
            ?? throw new KeyNotFoundException("Conta não encontrada. Entre de novo.");
        conta.SenhaHash = Senhas.HashPassword(conta, request.Senha);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<PortalPublicoDto>> PortaisAsync(CancellationToken ct)
    {
        var configs = await db.EmpresaConfigs.AsNoTracking()
            .Where(x => x.PortalEndereco != null && x.PortalEndereco != "")
            .Select(x => new { x.EmpresaId, x.PortalEndereco, x.Portal })
            .ToListAsync(ct);

        var ativos = configs
            .Where(x => PortalEmpresa.Ler(x.Portal).Ativo)
            .OrderBy(x => x.PortalEndereco)
            .ToList();
        if (ativos.Count == 0) return [];

        var lista = new List<PortalPublicoDto>(ativos.Count);
        foreach (var c in ativos)
        {
            var empresa = await empresas.ObterAsync(c.EmpresaId, ct);
            var portal = PortalEmpresa.Ler(c.Portal);
            lista.Add(new PortalPublicoDto(
                c.PortalEndereco!,
                empresa?.Nome ?? c.PortalEndereco!,
                empresa?.LogoUrl,
                portal.Apresentacao,
                empresa?.Endereco,
                empresa?.Telefone));
        }
        return lista.OrderBy(x => x.Nome, StringComparer.Create(new System.Globalization.CultureInfo("pt-BR"), true)).ToList();
    }

    private async Task ConsumirCodigoAsync(string email, string? codigo, CancellationToken ct)
    {
        var digitos = new string((codigo ?? "").Where(char.IsAsciiDigit).ToArray());
        if (digitos.Length != 6) throw new ArgumentException("O código tem 6 números.");

        var agora = DateTime.UtcNow;
        var registro = await db.CodigosAcesso
            .Where(x => x.Email == email && x.EmpresaId == EmpresaHub && x.UsadoEm == null && x.Expira > agora)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
        if (registro is null || registro.Tentativas >= MaxTentativas)
        {
            throw new ArgumentException("Código vencido ou já usado. Peça um novo.");
        }

        var esperado = Convert.FromBase64String(registro.CodigoHash);
        var recebido = Convert.FromBase64String(chave.Hash(email, digitos));
        if (!CryptographicOperations.FixedTimeEquals(esperado, recebido))
        {
            registro.Tentativas++;
            await db.SaveChangesAsync(ct);
            throw new ArgumentException(registro.Tentativas >= MaxTentativas
                ? "Código incorreto. As tentativas acabaram: peça um novo."
                : "Código incorreto. Confira o e-mail e tente de novo.");
        }
        registro.UsadoEm = agora;
        await db.SaveChangesAsync(ct);
    }

    private static void ExigirSenha(string? senha)
    {
        if (string.IsNullOrEmpty(senha) || senha.Length < SenhaMinima)
        {
            throw new ArgumentException($"A senha precisa ter ao menos {SenhaMinima} caracteres.");
        }
        if (senha.Length > 128) throw new ArgumentException("Senha: no máximo 128 caracteres.");
        if (senha.Any(char.IsWhiteSpace)) throw new ArgumentException("A senha não pode ter espaços.");
    }

    private static string NormalizarEmail(string? email)
    {
        var e = (email ?? "").Trim().ToLowerInvariant();
        if (e.Length is 0 or > 160 || e.Contains(' ')
            || !MailAddress.TryCreate(e, out var endereco) || endereco.Address != e || !endereco.Host.Contains('.'))
        {
            throw new ArgumentException("Informe um e-mail válido.");
        }
        return e;
    }
}
