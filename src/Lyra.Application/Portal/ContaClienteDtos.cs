namespace Lyra.Application.Portal;

public sealed record PedirCodigoContaRequest(string Email);

public sealed record CadastrarContaRequest(string Email, string Codigo, string Senha, string? Nome);

public sealed record EntrarSenhaRequest(string Email, string Senha);

public sealed record DefinirSenhaRequest(string Senha);

/// <summary>Empresa com agendamento online ligado, para o hub do cliente.</summary>
public sealed record PortalPublicoDto(string Endereco, string Nome, string? LogoUrl, string? Apresentacao);

public interface IContaClienteService
{
    Task PedirCodigoAsync(string? email, string? ip, CancellationToken ct);
    Task<SessaoClienteDto> CadastrarAsync(CadastrarContaRequest request, CancellationToken ct);
    Task<SessaoClienteDto> EntrarComSenhaAsync(EntrarSenhaRequest request, CancellationToken ct);
    Task DefinirSenhaAsync(int contaId, DefinirSenhaRequest request, CancellationToken ct);
    Task<IReadOnlyList<PortalPublicoDto>> PortaisAsync(CancellationToken ct);
}
