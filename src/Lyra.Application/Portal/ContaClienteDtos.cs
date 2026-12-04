namespace Lyra.Application.Portal;

public sealed record PedirCodigoContaRequest(string Email);

public sealed record CadastrarContaRequest(string Email, string Codigo, string Senha, string? Nome);

public sealed record EntrarSenhaRequest(string Email, string Senha);

/// <summary>Login no hub só com o código de 6 dígitos (sem senha).</summary>
public sealed record EntrarCodigoContaRequest(string Email, string Codigo);

public sealed record DefinirSenhaRequest(string Senha);

/// <summary>Atualiza nome/telefone da conta no hub (fora da página de uma empresa).</summary>
public sealed record AtualizarContaRequest(string Nome, string Telefone);

/// <summary>Empresa com agendamento online ligado, para o hub do cliente.</summary>
/// <param name="Endereco">Slug da página pública (ex.: <c>axionwave</c>).</param>
/// <param name="EnderecoLocal">Endereço físico do estabelecimento, se cadastrado.</param>
public sealed record PortalPublicoDto(
    string Endereco,
    string Nome,
    string? LogoUrl,
    string? Apresentacao,
    string? EnderecoLocal,
    string? Telefone);

public interface IContaClienteService
{
    Task PedirCodigoAsync(string? email, string? ip, CancellationToken ct);
    Task<SessaoClienteDto> CadastrarAsync(CadastrarContaRequest request, CancellationToken ct);
    Task<SessaoClienteDto> EntrarComSenhaAsync(EntrarSenhaRequest request, CancellationToken ct);
    Task<SessaoClienteDto> EntrarComCodigoAsync(EntrarCodigoContaRequest request, CancellationToken ct);
    Task<ContaClienteDto> ObterContaAsync(int contaId, CancellationToken ct);
    Task<ContaClienteDto> AtualizarContaAsync(int contaId, AtualizarContaRequest request, CancellationToken ct);
    Task DefinirSenhaAsync(int contaId, DefinirSenhaRequest request, CancellationToken ct);
    Task<IReadOnlyList<PortalPublicoDto>> PortaisAsync(CancellationToken ct);
}
