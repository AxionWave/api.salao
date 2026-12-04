using System.Text.RegularExpressions;

namespace Lyra.Infrastructure.Notificacoes;

/// <summary>Token e URL pública do AW.Arquivos (logo, foto do profissional).</summary>
public static partial class ArquivoPublico
{
    public static bool TokenValido(string? token) =>
        !string.IsNullOrWhiteSpace(token) && TokenArquivo().IsMatch(token);

    /// <summary>Normaliza o token gravado: null limpa; string inválida lança.</summary>
    public static string? NormalizarToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var t = token.Trim();
        if (!TokenArquivo().IsMatch(t))
        {
            throw new ArgumentException("Token de arquivo inválido.");
        }
        return t;
    }

    public static string? Url(string? baseArquivos, string? token)
    {
        var baseUrl = (baseArquivos ?? string.Empty).TrimEnd('/');
        if (token is null || baseUrl.Length == 0 || !TokenArquivo().IsMatch(token)) return null;
        return $"{baseUrl}/api/arquivos/publico/{token}";
    }

    [GeneratedRegex("^arq_[A-Za-z0-9_-]{16,72}$")]
    private static partial Regex TokenArquivo();
}
