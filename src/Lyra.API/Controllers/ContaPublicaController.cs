using Lyra.API.Auth;
using Lyra.Application.Portal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Lyra.API.Controllers;

/// <summary>
/// Conta do cliente fora da página de uma empresa: código para cadastro, senha e lista de portais.
/// </summary>
[ApiController]
[Route("api/salao/publico")]
public sealed class ContaPublicaController(IContaClienteService contas) : ControllerBase
{
    [HttpGet("portais")]
    public Task<IReadOnlyList<PortalPublicoDto>> Portais(CancellationToken ct) => contas.PortaisAsync(ct);

    [HttpPost("conta/codigo")]
    public async Task<ActionResult> PedirCodigo([FromBody] PedirCodigoContaRequest request, CancellationToken ct)
    {
        await contas.PedirCodigoAsync(request.Email, Ip(), ct);
        return NoContent();
    }

    [HttpPost("conta/cadastro")]
    public Task<SessaoClienteDto> Cadastrar([FromBody] CadastrarContaRequest request, CancellationToken ct) =>
        contas.CadastrarAsync(request, ct);

    [HttpPost("conta/entrar")]
    public Task<SessaoClienteDto> Entrar([FromBody] EntrarSenhaRequest request, CancellationToken ct) =>
        contas.EntrarComSenhaAsync(request, ct);

    [HttpPost("conta/entrar-codigo")]
    public Task<SessaoClienteDto> EntrarCodigo([FromBody] EntrarCodigoContaRequest request, CancellationToken ct) =>
        contas.EntrarComCodigoAsync(request, ct);

    [HttpGet("conta")]
    [Authorize(AuthenticationSchemes = TokensCliente.Esquema)]
    public async Task<ActionResult<ContaClienteDto>> Conta(CancellationToken ct)
    {
        if (TokensCliente.ContaId(User) is not int contaId) return Unauthorized();
        return await contas.ObterContaAsync(contaId, ct);
    }

    [HttpPut("conta")]
    [Authorize(AuthenticationSchemes = TokensCliente.Esquema)]
    public async Task<ActionResult<ContaClienteDto>> AtualizarConta([FromBody] AtualizarContaRequest request, CancellationToken ct)
    {
        if (TokensCliente.ContaId(User) is not int contaId) return Unauthorized();
        return await contas.AtualizarContaAsync(contaId, request, ct);
    }

    [HttpPut("conta/senha")]
    [Authorize(AuthenticationSchemes = TokensCliente.Esquema)]
    public async Task<ActionResult> DefinirSenha([FromBody] DefinirSenhaRequest request, CancellationToken ct)
    {
        if (TokensCliente.ContaId(User) is not int contaId) return Unauthorized();
        await contas.DefinirSenhaAsync(contaId, request, ct);
        return NoContent();
    }

    private string? Ip()
    {
        var encaminhado = Request.Headers["X-Forwarded-For"].ToString().Split(',')[0].Trim();
        var ip = encaminhado.Length > 0 ? encaminhado : HttpContext.Connection.RemoteIpAddress?.ToString();
        return string.IsNullOrEmpty(ip) ? null : ip.Length > 64 ? ip[..64] : ip;
    }
}
