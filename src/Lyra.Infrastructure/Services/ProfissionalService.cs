using Lyra.Application.Abstractions;
using Lyra.Application.Agendamentos;
using Lyra.Application.Profissionais;
using Lyra.Infrastructure.Notificacoes;
using Lyra.Infrastructure.Persistence;
using Lyra.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Lyra.Infrastructure.Services;

public sealed class ProfissionalService(LyraDbContext db) : IProfissionalService
{
    private static readonly HashSet<string> Cores = ["copper", "ember", "ok", "warn", "destructive"];
    private static readonly TimeOnly PadraoInicio = new(9, 0);
    private static readonly TimeOnly PadraoFim = new(19, 0);
    private const int MaxFaixasPorDia = 6;
    private const int MaxItensImpacto = 20;

    public async Task<ListaProfissionaisResponse> ListarAsync(
        int empresaId,
        string? busca,
        bool? ativo,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > 100 ? 10 : pageSize;

        var q = db.Profissionais.AsNoTracking()
            .Include(p => p.Disponibilidades)
            .Where(p => p.EmpresaId == empresaId);
        if (ativo is bool flag)
        {
            q = q.Where(p => p.Ativo == flag);
        }
        if (!string.IsNullOrWhiteSpace(busca))
        {
            var termo = busca.Trim().ToLower();
            q = q.Where(p => p.Nome.ToLower().Contains(termo));
        }

        var total = await q.CountAsync(ct);
        var itens = await q
            .OrderByDescending(p => p.Ativo)
            .ThenBy(p => p.Nome)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new ListaProfissionaisResponse(itens.Select(Map).ToList(), total, page, pageSize);
    }

    public async Task<ProfissionalDto?> ObterAsync(int empresaId, int id, CancellationToken ct)
    {
        var p = await db.Profissionais.AsNoTracking()
            .Include(x => x.Disponibilidades)
            .FirstOrDefaultAsync(x => x.Id == id && x.EmpresaId == empresaId, ct);
        return p is null ? null : Map(p);
    }

    public async Task<ProfissionalDto> CriarAsync(int empresaId, SalvarProfissionalRequest request, CancellationToken ct)
    {
        if (request.PessoaId is not > 0)
        {
            throw new ArgumentException("Cadastre a pessoa no Core antes de criar o profissional.");
        }

        var entidade = new Profissional { EmpresaId = empresaId, PessoaId = request.PessoaId };
        Aplicar(entidade, request, criar: true);
        entidade.DataCriacao = DateTime.UtcNow;
        db.Profissionais.Add(entidade);
        await SalvarAsync(ct);
        return Map(entidade);
    }

    public async Task<ProfissionalDto> AtualizarAsync(int empresaId, int id, SalvarProfissionalRequest request, CancellationToken ct)
    {
        var entidade = await db.Profissionais
            .Include(x => x.Disponibilidades)
            .FirstOrDefaultAsync(x => x.Id == id && x.EmpresaId == empresaId, ct)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");
        Aplicar(entidade, request, criar: false);
        entidade.DataAtualizacao = DateTime.UtcNow;
        await SalvarAsync(ct);
        return Map(entidade);
    }

    public async Task<ProfissionalDto> AlterarAtivoAsync(int empresaId, int id, bool ativo, CancellationToken ct)
    {
        var entidade = await db.Profissionais
            .Include(x => x.Disponibilidades)
            .FirstOrDefaultAsync(x => x.Id == id && x.EmpresaId == empresaId, ct)
            ?? throw new KeyNotFoundException("Profissional não encontrado.");
        entidade.Ativo = ativo;
        entidade.DataAtualizacao = DateTime.UtcNow;
        await SalvarAsync(ct);
        return Map(entidade);
    }

    public async Task<ImpactoProfissionalResponse> ImpactoAsync(
        int empresaId,
        int id,
        ImpactoProfissionalRequest request,
        CancellationToken ct)
    {
        if (!await db.Profissionais.AnyAsync(p => p.Id == id && p.EmpresaId == empresaId, ct))
        {
            throw new KeyNotFoundException("Profissional não encontrado.");
        }
        var faixas = request.Ativo ? NormalizarIntervalos(request.Disponibilidades) : [];
        if (request.Ativo && faixas.Count == 0)
        {
            return new ImpactoProfissionalResponse(0, []);
        }

        var agora = DateTime.UtcNow;
        var futuros = await db.Agendamentos.AsNoTracking()
            .Where(a => a.EmpresaId == empresaId
                && a.ProfissionalId == id
                && a.Fim > agora
                && (a.Status == StatusAgendamento.Agendado
                    || a.Status == StatusAgendamento.Confirmado
                    || a.Status == StatusAgendamento.EmAtendimento))
            .OrderBy(a => a.Inicio)
            .Select(a => new AgendamentoAfetadoDto(a.Id, a.Inicio, a.Fim, a.Cliente.Nome, a.Status))
            .ToListAsync(ct);

        if (request.Ativo)
        {
            var fuso = await FusoHorarioEmpresa.ObterAsync(db, empresaId, ct);
            futuros = futuros.Where(a => !CabeNoExpediente(faixas, a.Inicio, a.Fim, fuso)).ToList();
        }
        return new ImpactoProfissionalResponse(futuros.Count, futuros.Take(MaxItensImpacto).ToList());
    }

    private static bool CabeNoExpediente(
        List<(int Dia, TimeOnly Inicio, TimeOnly Fim)> faixas,
        DateTime inicio,
        DateTime fim,
        TimeZoneInfo fuso)
    {
        var localInicio = TimeZoneInfo.ConvertTimeFromUtc(inicio, fuso);
        var localFim = TimeZoneInfo.ConvertTimeFromUtc(fim, fuso);
        var minutoInicio = localInicio.TimeOfDay.TotalMinutes;
        var minutoFim = (localFim - localInicio.Date).TotalMinutes;
        return faixas.Any(f =>
            f.Dia == (int)localInicio.DayOfWeek
            && f.Inicio.ToTimeSpan().TotalMinutes <= minutoInicio
            && minutoFim <= f.Fim.ToTimeSpan().TotalMinutes);
    }

    private async Task SalvarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex, out var constraint))
        {
            if (constraint.Contains("pessoa", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Esta pessoa já está vinculada como profissional nesta empresa.");
            }
            throw new InvalidOperationException("Já existe um profissional com este nome nesta empresa.");
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex, out string constraint)
    {
        constraint = string.Empty;
        if (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            constraint = pg.ConstraintName ?? string.Empty;
            return true;
        }
        return ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    private static void Aplicar(Profissional entidade, SalvarProfissionalRequest request, bool criar)
    {
        var nome = (request.Nome ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(nome))
        {
            throw new ArgumentException("Nome é obrigatório.");
        }
        if (nome.Length > 120)
        {
            throw new ArgumentException("Nome deve ter no máximo 120 caracteres.");
        }

        var cor = string.IsNullOrWhiteSpace(request.Cor) ? "copper" : request.Cor.Trim().ToLowerInvariant();
        if (!Cores.Contains(cor))
        {
            throw new ArgumentException("Cor da agenda inválida.");
        }

        entidade.Nome = nome;
        if (request.PessoaId is > 0)
        {
            entidade.PessoaId = request.PessoaId;
        }
        entidade.Cor = cor;
        entidade.FotoToken = ArquivoPublico.NormalizarToken(request.FotoToken);
        entidade.Ativo = request.Ativo;

        var intervalos = NormalizarIntervalos(request.Disponibilidades);
        if (intervalos.Count == 0)
        {
            if (!criar && entidade.Disponibilidades.Count > 0)
            {
                return;
            }
            intervalos = PadraoSemanal();
        }

        entidade.Disponibilidades.Clear();
        foreach (var (dia, inicio, fim) in intervalos)
        {
            entidade.Disponibilidades.Add(new Disponibilidade
            {
                DiaSemana = dia,
                Inicio = inicio,
                Fim = fim
            });
        }
    }

    private static List<(int Dia, TimeOnly Inicio, TimeOnly Fim)> NormalizarIntervalos(
        IReadOnlyList<IntervaloDto>? lista)
    {
        if (lista is null || lista.Count == 0)
        {
            return [];
        }

        var result = new List<(int Dia, TimeOnly Inicio, TimeOnly Fim)>();
        foreach (var item in lista)
        {
            if (item.DiaSemana is < 0 or > 6)
            {
                throw new ArgumentException("Dia da semana deve ser 0 (domingo) a 6 (sábado).");
            }
            if (!TimeOnly.TryParse(item.Inicio, out var inicio) || !TimeOnly.TryParse(item.Fim, out var fim))
            {
                throw new ArgumentException("Horário inválido. Use HH:mm.");
            }
            if (fim <= inicio)
            {
                throw new ArgumentException("O fim do expediente deve ser depois do início.");
            }
            result.Add((item.DiaSemana, inicio, fim));
        }

        foreach (var dia in result.GroupBy(r => r.Dia))
        {
            if (dia.Count() > MaxFaixasPorDia)
            {
                throw new ArgumentException($"Use no máximo {MaxFaixasPorDia} faixas de horário por dia.");
            }
            var ordenadas = dia.OrderBy(r => r.Inicio).ToList();
            for (var i = 1; i < ordenadas.Count; i++)
            {
                if (ordenadas[i].Inicio < ordenadas[i - 1].Fim)
                {
                    throw new ArgumentException("Há faixas de horário sobrepostas no mesmo dia.");
                }
            }
        }

        return result.OrderBy(r => r.Dia).ThenBy(r => r.Inicio).ToList();
    }

    private static List<(int Dia, TimeOnly Inicio, TimeOnly Fim)> PadraoSemanal()
    {
        var lista = new List<(int, TimeOnly, TimeOnly)>();
        for (var d = 1; d <= 6; d++)
        {
            lista.Add((d, PadraoInicio, PadraoFim));
        }
        return lista;
    }

    private static ProfissionalDto Map(Profissional p) => new(
        p.Id,
        p.EmpresaId,
        p.PessoaId,
        p.Nome,
        p.Cor,
        p.FotoToken,
        p.Ativo,
        p.Disponibilidades
            .OrderBy(d => d.DiaSemana)
            .ThenBy(d => d.Inicio)
            .Select(d => new IntervaloDto(d.DiaSemana, d.Inicio.ToString("HH:mm"), d.Fim.ToString("HH:mm")))
            .ToList(),
        p.DataCriacao,
        p.DataAtualizacao);
}
