using System.Text.RegularExpressions;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Application.MindMaps;

/// <summary>
/// Validação do documento do mapa antes de protegê-lo: limites, formato dos ids, tipos de bloco e
/// anexos que pertencem ao paciente (um mapa nunca referencia material de outro paciente).
/// </summary>
public static partial class MindMapValidator
{
    public static void Validate(SaveMindMapRequest request, MindMapReferences references)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(references);

        if (request.Nodes.Count > MindMapLimits.MaxNodes)
        {
            Fail("mindmap.too-many-nodes", $"O mapa pode ter no máximo {MindMapLimits.MaxNodes} blocos.");
        }

        if (request.Edges.Count > MindMapLimits.MaxEdges)
        {
            Fail("mindmap.too-many-edges", $"O mapa pode ter no máximo {MindMapLimits.MaxEdges} conexões.");
        }

        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in request.Nodes)
        {
            ValidateId(node.Id);
            if (!nodeIds.Add(node.Id))
            {
                Fail("mindmap.duplicate-node", "Há blocos repetidos no mapa.");
            }

            ValidateNode(node, references);
        }

        var edgeIds = new HashSet<string>(StringComparer.Ordinal);
        var pairs = new HashSet<(string, string)>();
        foreach (var edge in request.Edges)
        {
            ValidateId(edge.Id);
            if (!edgeIds.Add(edge.Id))
            {
                Fail("mindmap.duplicate-edge", "Há conexões repetidas no mapa.");
            }

            if (!nodeIds.Contains(edge.From) || !nodeIds.Contains(edge.To))
            {
                Fail("mindmap.edge-invalid", "Uma conexão aponta para um bloco que não existe.");
            }

            if (edge.From == edge.To)
            {
                Fail("mindmap.edge-invalid", "Um bloco não pode ser conectado a ele mesmo.");
            }

            // A mesma ligação nos dois sentidos conta como repetida.
            var pair = string.CompareOrdinal(edge.From, edge.To) < 0 ? (edge.From, edge.To) : (edge.To, edge.From);
            if (!pairs.Add(pair))
            {
                Fail("mindmap.duplicate-edge", "Esses blocos já estão conectados.");
            }

            if (edge.Label is { Length: > MindMapLimits.MaxLabelLength })
            {
                Fail("mindmap.text-too-long", $"O rótulo da conexão deve ter até {MindMapLimits.MaxLabelLength} caracteres.");
            }
        }
    }

    private static void ValidateNode(MindMapNodeDto node, MindMapReferences references)
    {
        if (!MindMapNodeKinds.All.Contains(node.Kind))
        {
            Fail("mindmap.node-kind", "Tipo de bloco desconhecido.");
        }

        if (!double.IsFinite(node.X) || !double.IsFinite(node.Y)
            || Math.Abs(node.X) > MindMapLimits.MaxCoordinate || Math.Abs(node.Y) > MindMapLimits.MaxCoordinate)
        {
            Fail("mindmap.node-position", "Posição de bloco inválida.");
        }

        if (node.Title is { Length: > MindMapLimits.MaxTitleLength })
        {
            Fail("mindmap.text-too-long", $"O título do bloco deve ter até {MindMapLimits.MaxTitleLength} caracteres.");
        }

        if (node.Text is { Length: > MindMapLimits.MaxTextLength })
        {
            Fail("mindmap.text-too-long", $"O texto do bloco deve ter até {MindMapLimits.MaxTextLength} caracteres.");
        }

        if (node.Color is not null && !MindMapColors.All.Contains(node.Color))
        {
            Fail("mindmap.node-color", "Cor de bloco inválida.");
        }

        switch (node.Kind)
        {
            case MindMapNodeKinds.Audio when node.AudioId is not { } audioId || !references.AudioIds.Contains(audioId):
                Fail("mindmap.attachment-invalid", "O áudio anexado não pertence a este paciente ou foi excluído.");
                break;
            case MindMapNodeKinds.Image when node.ImageId is not { } imageId || !references.ImageIds.Contains(imageId):
                Fail("mindmap.attachment-invalid", "A imagem anexada não pertence a este paciente.");
                break;
            case MindMapNodeKinds.Excerpt when node.RecordId is not { } recordId || !references.RecordIds.Contains(recordId):
                Fail("mindmap.attachment-invalid", "O trecho precisa vir de um registro finalizado deste paciente.");
                break;
            case MindMapNodeKinds.Excerpt when string.IsNullOrWhiteSpace(node.Text):
                Fail("mindmap.excerpt-empty", "Escreva o trecho do registro.");
                break;
            case MindMapNodeKinds.Focus or MindMapNodeKinds.Note when string.IsNullOrWhiteSpace(node.Title) && string.IsNullOrWhiteSpace(node.Text):
                Fail("mindmap.note-empty", "Uma nota precisa de título ou texto.");
                break;
        }
    }

    private static void ValidateId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MindMapLimits.MaxIdLength || !IdPattern().IsMatch(id))
        {
            Fail("mindmap.id-invalid", "Identificador de bloco ou conexão inválido.");
        }
    }

    private static void Fail(string code, string message) => throw new BusinessRuleException(code, message);

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex IdPattern();
}

/// <summary>Tipo da imagem pela assinatura do conteúdo (nunca pela extensão ou cabeçalho enviados).</summary>
public static class MindMapImageValidator
{
    public static string? DetectContentType(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }
}
