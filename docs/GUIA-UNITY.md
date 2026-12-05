# Construtor de Pista de Autorama na Unity

Guia do construtor de autorama na Unity: vista de cima, mesa quadriculada, pista de 2 trilhos, peças que encaixam umas nas outras a partir de uma base de largada.

> **A versão em HTML acabou (seção 38).** O `html/index.html` foi removido; a última versão está na tag `html-final`. As menções ao HTML nas seções abaixo são histórico: contam de onde veio cada regra e os testes feitos na época.

A ideia central: **a pista é uma lista de peças, e a posição de cada peça não é guardada: ela é recalculada a partir da largada toda vez que algo muda.** Inserir, remover, trocar ou inverter uma peça é só mexer na lista e reconstruir.

---

## 1. Conceitos

| Conceito | O que é |
|---|---|
| **Célula** | Unidade da grade. 1 célula = 1 unidade da Unity = largura da pista (2 trilhos). |
| **Pose** | Posição no plano da mesa + direção (ângulo). Todo encaixe entre peças é uma pose. |
| **Peça** | Sabe calcular a pose em qualquer ponto do seu comprimento (`t` de 0 a 1), partindo da pose de entrada. |
| **Segmento** | Peça já posicionada: pose de entrada `a` e pose de saída `b`. |
| **Ponto de inserção** | Fim da pista, ou o fim da peça selecionada. |

### Medidas das peças (em células)

| Peça | Tipo | Medida | Observação |
|---|---|---|---|
| Base de largada | reta | 2 | Sempre a peça 0. Não pode ser removida. |
| Reta curta | reta | 2 | |
| Reta comprida | reta | 4 | Linha forte da grade a cada 4 células. |
| Reta curtinha | reta | 1 | Ajuste fino: sem ela, um 8 não fecha (seção 16.8). |
| Curva longa | curva | 90°, raio 2,5 | Ocupa um bloco de 3×3 células. |
| Meia curva | curva | 45°, raio 2,5 | Duas meias curvas = uma curva longa. |

O raio 2,5 na linha central faz a borda interna ter raio 2 e a externa raio 3. Com a pista ocupando exatamente uma fileira de células, uma curva de 90° termina alinhada à grade de novo. Curvas de 45° saem na diagonal, que é o comportamento esperado.

Os trilhos ficam a ±0,25 célula da linha central. **Trilho 1 à esquerda, trilho 2 à direita** de quem pilota.

### Sistema de coordenadas

- A mesa fica no plano **XZ** (Y para cima). Uma `Pose2` usa `Vector2(x, z)`.
- Ângulo em graus: **0 = +X**, crescendo no sentido **anti-horário** visto de cima (rumo a +Z).
- `dir = +1` vira à **direita** (o ângulo diminui) e `dir = -1` vira à **esquerda**.
- Para girar um objeto pela pose: `Quaternion.Euler(0, -heading, 0)`. Modele os carrinhos apontando para **+X**.

> O JSON de pista usa Y para baixo (herança do HTML). Na seção 9 tem a conversão.

---

## 2. Montagem do projeto

1. Unity 6 (ou 2022.3+), template **Universal 3D (URP)**.
2. Instale o pacote **Input System** e aceite reiniciar.
3. Câmera: posição `(16, 30, 10)`, rotação `(90, 0, 0)`, **Projection: Orthographic**. Isso dá a vista de cima.
4. Crie as pastas:

```
Assets/Autorama/
  Scripts/      TrackMath.cs, PieceDefinition.cs, TrackPieceView.cs, TrackBuilder.cs,
                GridBoard.cs, TopDownCamera.cs, LanePath.cs, CarRunner.cs, TrackSave.cs, BuilderUI.cs
  Pieces/       5 assets de PieceDefinition
  Materials/    Asfalto, Borda, Trilho, Fenda, FaixaVermelha, FaixaAzul, Fantasma
  Texturas/     as imagens da pasta Texturas/ deste projeto (seção 5.1)
  Prefabs/      TrackPiece.prefab, Carrinho1.prefab, Carrinho2.prefab
  UI/           Builder.uxml, Builder.uss
```

5. Materiais em **URP/Unlit**, que deixa a vista de cima limpa, sem sombra:
   - Asfalto `#2F3533`, Borda `#F2F2EC`, Trilho `#AEB4B8`, Fenda `#0E1110`
   - FaixaVermelha `#D3261C` e FaixaAzul `#1F5ED4`, com Surface Type **Transparent** e alfa por volta de 0,2
   - Fantasma: amarelo `#E9A800`, Transparent, alfa 0,3

---

## 3. Definição das peças

`PieceDefinition.cs`: um ScriptableObject por tipo de peça.

```csharp
using UnityEngine;

public enum PieceKind { Straight, Curve }

[CreateAssetMenu(menuName = "Autorama/Peça")]
public class PieceDefinition : ScriptableObject
{
    public string id = "reta-curta";       // usado no save: reta-curta, reta-comprida, curva-longa, meia-curva
    public string displayName = "Reta curta";
    public PieceKind kind = PieceKind.Straight;
    public float length = 2f;              // retas
    public float angle = 90f;              // curvas, em graus
    public float radius = 2.5f;            // curvas, raio da linha central
    public bool isStart;

    public float CenterLength =>
        kind == PieceKind.Straight ? length : angle * Mathf.Deg2Rad * radius;

    // offset > 0 = lado direito. Numa curva à direita (dir = +1) o centro fica à direita,
    // então o trilho da direita tem raio menor.
    public float LaneLength(int dir, float offset) =>
        kind == PieceKind.Straight ? length : angle * Mathf.Deg2Rad * (radius - dir * offset);
}
```

Crie os 5 assets em `Pieces/` (botão direito, **Create > Autorama > Peça**) com as medidas da tabela. Na Base de largada, marque `isStart`.

---

## 4. Geometria

`TrackMath.cs` é o coração do construtor. Tudo depende de `PoseAt`.

```csharp
using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public struct Pose2
{
    public Vector2 pos;     // (x, z) no plano da mesa
    public float heading;   // graus: 0 = +X, anti-horário positivo

    public Pose2(Vector2 pos, float heading) { this.pos = pos; this.heading = heading; }
    public Vector3 World(float y = 0f) => new Vector3(pos.x, y, pos.y);
    public Quaternion Rotation => Quaternion.Euler(0f, -heading, 0f);
}

public static class TrackMath
{
    public const float TrackWidth = 1f;
    public const float LaneOffset = 0.25f;
    public static readonly float[] Lanes = { -LaneOffset, LaneOffset }; // trilho 1, trilho 2

    public static Vector2 Dir(float deg)
    {
        float r = deg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
    }

    public static float Normalize(float h) => Mathf.Repeat(h, 360f);

    // Pose a uma fração t (0..1) da peça, partindo da pose de entrada a.
    public static Pose2 PoseAt(Pose2 a, PieceDefinition d, int dir, float t)
    {
        if (d.kind == PieceKind.Straight)
            return new Pose2(a.pos + Dir(a.heading) * d.length * t, a.heading);

        Vector2 center = a.pos + Dir(a.heading - 90f * dir) * d.radius;
        float h = a.heading - dir * d.angle * t;
        return new Pose2(center + Dir(h + 90f * dir) * d.radius, h);
    }

    // Deslocamento lateral: o > 0 = direita de quem pilota.
    public static Vector2 Offset(Pose2 p, float o) => p.pos + Dir(p.heading - 90f) * o;

    public static List<Pose2> Sample(Pose2 a, PieceDefinition d, int dir, float degPerStep = 4f)
    {
        int n = d.kind == PieceKind.Straight ? 1 : Mathf.CeilToInt(d.angle / degPerStep);
        var list = new List<Pose2>(n + 1);
        for (int k = 0; k <= n; k++) list.Add(PoseAt(a, d, dir, k / (float)n));
        return list;
    }

    // Encaixa a largada na grade: a pista sempre ocupa uma fileira inteira de células.
    public static Pose2 SnapStart(Pose2 o)
    {
        float h = Normalize(Mathf.Round(o.heading / 90f) * 90f);
        bool horizontal = Mathf.Approximately(h % 180f, 0f);
        return horizontal
            ? new Pose2(new Vector2(Mathf.Round(o.pos.x), Mathf.Floor(o.pos.y) + 0.5f), h)
            : new Pose2(new Vector2(Mathf.Floor(o.pos.x) + 0.5f, Mathf.Round(o.pos.y)), h);
    }
}
```

**Teste rápido:** partindo de `(0,0)` com heading 0, uma curva longa à direita (`dir = +1`) precisa terminar em `(2.5, -2.5)` com heading -90. Se der isso, a geometria está certa.

---

## 5. Malha de cada peça

Cada peça vira uma malha gerada em código: várias "faixas" paralelas à linha central, uma por material.

`TrackPieceView.cs`:

```csharp
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer), typeof(MeshCollider))]
public class TrackPieceView : MonoBehaviour
{
    public int index;           // posição na lista; usado para seleção por clique
    Mesh mesh;

    // Ordem dos materiais: 0 asfalto, 1 faixa vermelha, 2 faixa azul, 3 borda, 4 trilho, 5 fenda
    public void Build(Pose2 a, PieceDefinition def, int dir, Material[] mats)
    {
        var poses = TrackMath.Sample(a, def, dir);
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var subs = new List<int>[6];
        for (int i = 0; i < subs.Length; i++) subs[i] = new List<int>();

        AddStrip(v, uv, subs[0], poses, -0.5f, 0.5f, 0f);
        AddStrip(v, uv, subs[1], poses, -0.46f, -0.04f, 0.001f);
        AddStrip(v, uv, subs[2], poses, 0.04f, 0.46f, 0.001f);
        AddStrip(v, uv, subs[3], poses, -0.47f, -0.43f, 0.002f);
        AddStrip(v, uv, subs[3], poses, 0.43f, 0.47f, 0.002f);
        foreach (float lane in TrackMath.Lanes)
        {
            AddStrip(v, uv, subs[4], poses, lane - 0.08f, lane - 0.05f, 0.003f);
            AddStrip(v, uv, subs[4], poses, lane + 0.05f, lane + 0.08f, 0.003f);
            AddStrip(v, uv, subs[5], poses, lane - 0.022f, lane + 0.022f, 0.004f);
        }

        if (mesh == null) { mesh = new Mesh(); mesh.name = "Peça"; }
        mesh.Clear();
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.subMeshCount = subs.Length;
        for (int i = 0; i < subs.Length; i++) mesh.SetTriangles(subs[i], i);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        GetComponent<MeshFilter>().sharedMesh = mesh;
        GetComponent<MeshRenderer>().sharedMaterials = mats;
        var col = GetComponent<MeshCollider>();
        col.sharedMesh = null;      // força o collider a reler a malha
        col.sharedMesh = mesh;
    }

    // Faixa entre os deslocamentos o1 (esquerda) e o2 (direita), na altura y.
    static void AddStrip(List<Vector3> v, List<Vector2> uv, List<int> tri,
                         List<Pose2> poses, float o1, float o2, float y)
    {
        int start = v.Count;
        float dist = 0f;
        for (int i = 0; i < poses.Count; i++)
        {
            if (i > 0) dist += Vector2.Distance(poses[i].pos, poses[i - 1].pos);
            Vector2 l = TrackMath.Offset(poses[i], o1), r = TrackMath.Offset(poses[i], o2);
            v.Add(new Vector3(l.x, y, l.y));
            v.Add(new Vector3(r.x, y, r.y));
            uv.Add(new Vector2(0f, dist));
            uv.Add(new Vector2(1f, dist));
            if (i > 0)
            {
                int k = start + i * 2;    // sentido horário visto de cima = face virada para a câmera
                tri.Add(k - 2); tri.Add(k);     tri.Add(k - 1);
                tri.Add(k - 1); tri.Add(k);     tri.Add(k + 1);
            }
        }
    }

    void OnDestroy() { if (mesh != null) Destroy(mesh); }
}
```

Monte `TrackPiece.prefab` com esse componente (MeshFilter, MeshRenderer e MeshCollider entram sozinhos).

**Detalhes que dão cara de autorama:**
- **Zebra nas curvas:** uma faixa extra no lado de fora (`-dir * 0.43` a `-dir * 0.47`) com material de textura listrada vermelha e branca. O UV `y = dist` já faz a textura repetir ao longo da curva.
- **Bandeirada na largada:** um Quad filho com textura quadriculada, atravessado na pista a 1,2 célula do início.
- **Emendas:** um Quad bem fino e escuro na pose `a` de cada peça, a partir da segunda.

### 5.1 Texturas prontas

A pasta `Texturas/` traz as imagens. Copie para `Assets/Autorama/Texturas/`. Todas usam as cores do HTML.

| Arquivo | Tamanho | Uso | Import Settings |
|---|---|---|---|
| `pista-reta.png` | 512×512 | Pista inteira num só material: asfalto, faixas, trilhos, fendas e bordas | Default, **Wrap: Repeat** |
| `pista-curva-direita.png` | 512×512 | Igual, com zebra no lado de fora (esquerdo) | Default, Repeat |
| `pista-curva-esquerda.png` | 512×512 | Igual, com zebra no lado de fora (direito) | Default, Repeat |
| `pista-curva-inclinada-direita.png`, `pista-curva-inclinada-esquerda.png` | 512×512 | Curvas inclinadas: listras amarelas atravessando a pista (4 por célula), clareiam rumo ao lado de fora e têm muro em vez de zebra (seção 16) | Default, Repeat |
| `asfalto.png` | 512×512 | Só o asfalto, se você montar com várias faixas (seção 5) | Default, Repeat |
| `zebra.png` | 64×256 | Zebra avulsa, 4 listras por célula | Default, Repeat |
| `bandeirada.png` | 512×128 | Linha de chegada: 1 célula × 0,25 célula | Default, **Clamp** |
| `grade-mesa.png` | 256×256 | Bloco de 4×4 células para a mesa (substitui a textura gerada em código da seção 7) | Default, Repeat, Aniso 8 |
| `sobreposicao.png` | 128×128 | Listras laranja para peças sobrepostas (transparente) | Default, Repeat, Alpha Is Transparency |
| `seta-insercao.png` | 256×256 | Seta amarela do ponto de inserção, aponta para +X | Sprite ou Default, Clamp, Alpha Is Transparency |
| `carrinho-vermelho.png`, `carrinho-azul.png` | 640×384 | Carrinhos vistos de cima, frente para +X | Default, Clamp, Alpha Is Transparency |
| `icone-*.png` (13 arquivos) | 256×256 | Ícones da paleta, todos na mesma escala, incluindo curvas inclinadas e rampas | **Sprite (2D and UI)** |

**Opção mais simples para a malha:** em vez das 6 faixas da seção 5, use uma faixa só (`AddStrip(..., -0.5f, 0.5f, 0f)`) com um destes materiais:
- `pista-reta.png` nas retas;
- `pista-curva-direita.png` quando `dir = +1`;
- `pista-curva-esquerda.png` quando `dir = -1`.

O UV já está pronto: `u` atravessa a pista da esquerda (0) para a direita (1), e `v` repete a cada célula, porque `AddStrip` grava `v = distância`. Uma malha com um submesh e um material por peça.

**Mesa com a imagem:** no `GridBoard`, troque a geração da textura por `public Texture2D gridTexture;` e use `mat.mainTexture = gridTexture;`. O `mainTextureScale` continua `largura / 4` × `altura / 4`.

**Carrinhos:** um Quad deitado (`rotation (90, 0, 0)`) com escala `(0.64, 0.384, 1)` e material URP/Unlit **Transparent** com a textura do carrinho. Com esse tamanho, 1 pixel da imagem = 1 milésimo de célula, e a carroceria mede 0,60 × 0,32 célula, a mesma caixa de colisão da seção 15.8.

**Seta:** Quad de `(1.28, 1.28, 1)`. O centro da imagem fica 0,25 célula à frente da linha da seta, então desloque o Quad 0,25 para a frente da `InsertPose`.

**Ícones na UI Toolkit:** `button.style.backgroundImage = new StyleBackground(sprite);` ou, no USS, `background-image: url("project://database/Assets/Autorama/Texturas/icone-reta-curta.png");`.

**Gerar de novo com outras cores:** o script `ferramentas/gen-texturas.js` cria todas as imagens. Mude as cores no bloco `C` e rode:

```
node ferramentas/gen-texturas.js Assets/Autorama/Texturas
```

Rode na raiz do repositório. Depois, na Unity, use o menu **Autorama > Atualizar materiais e ícones**.

---

## 6. O construtor

`TrackBuilder.cs` guarda a lista, recalcula as posições e expõe as ações.

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class PieceInstance
{
    public PieceDefinition def;
    public int dir;                         // 0 em retas, -1 esquerda, +1 direita
    public PieceInstance(PieceDefinition def, int dir) { this.def = def; this.dir = dir; }
}

public struct Segment { public PieceInstance piece; public Pose2 a, b; }

public class TrackBuilder : MonoBehaviour
{
    [Header("Peças")]
    public PieceDefinition start, shortStraight, longStraight, curve, halfCurve;
    [Header("Visual")]
    public TrackPieceView piecePrefab;
    public Material[] materials;            // 6, na ordem do TrackPieceView
    public Vector2Int board = new Vector2Int(32, 20);
    public float cellCm = 15f;

    public Pose2 origin = new Pose2(new Vector2(8f, 12.5f), 0f);
    public readonly List<PieceInstance> pieces = new();
    public readonly List<Segment> segments = new();
    public readonly HashSet<int> overlaps = new();
    public int selected = -1;               // -1 = inserir no fim
    public bool IsClosed { get; private set; }
    public float CenterLength { get; private set; }
    public float[] LaneLengths { get; } = new float[2];
    public bool Playing;

    public event Action Changed;

    readonly List<TrackPieceView> views = new();
    readonly Stack<string> undo = new(), redo = new();

    void Start()
    {
        pieces.Add(new PieceInstance(start, 0));
        Rebuild();
    }

    // ---------- Ações ----------
    public int InsertIndex => selected < 0 ? pieces.Count : selected + 1;
    public Pose2 InsertPose => selected < 0 ? segments[^1].b : segments[selected].b;

    public void Add(PieceDefinition def, int dir) => Commit(() =>
    {
        int at = InsertIndex;
        pieces.Insert(at, new PieceInstance(def, dir));
        if (selected >= 0) selected = at;   // continua encaixando em sequência
    });

    public void RemoveSelected()
    {
        if (selected <= 0) return;          // a largada não sai
        Commit(() => { pieces.RemoveAt(selected); selected--; });
    }

    public void RemoveLast()
    {
        if (pieces.Count < 2) return;
        Commit(() => { pieces.RemoveAt(pieces.Count - 1); if (selected >= pieces.Count) selected = -1; });
    }

    public void FlipSelected()
    {
        if (selected <= 0 || pieces[selected].def.kind != PieceKind.Curve) return;
        Commit(() => pieces[selected].dir *= -1);
    }

    public void SwapSelected(PieceDefinition def, int dir)
    {
        if (selected <= 0) return;
        Commit(() => pieces[selected] = new PieceInstance(def, dir));
    }

    public void RotateStart() => Commit(() =>
    {
        Vector2 mid = origin.pos + TrackMath.Dir(origin.heading);    // centro da largada
        float h = origin.heading + 90f;
        origin = TrackMath.SnapStart(new Pose2(mid - TrackMath.Dir(h), h));
    });

    public void Select(int i) { selected = (i == selected) ? -1 : i; Rebuild(); }

    // ---------- Desfazer ----------
    public void BeginEdit() { undo.Push(TrackSave.ToJson(this)); redo.Clear(); }

    void Commit(Action change)
    {
        BeginEdit();
        change();
        Rebuild();
    }

    public void Undo() { if (undo.Count == 0) return; redo.Push(TrackSave.ToJson(this)); TrackSave.FromJson(this, undo.Pop()); }
    public void Redo() { if (redo.Count == 0) return; undo.Push(TrackSave.ToJson(this)); TrackSave.FromJson(this, redo.Pop()); }

    // ---------- Reconstrução ----------
    public void Rebuild()
    {
        if (selected >= pieces.Count) selected = -1;
        segments.Clear();
        var conn = origin;
        foreach (var p in pieces)
        {
            var b = TrackMath.PoseAt(conn, p.def, p.dir, 1f);
            b.heading = TrackMath.Normalize(b.heading);
            segments.Add(new Segment { piece = p, a = conn, b = b });
            conn = b;
        }

        while (views.Count < segments.Count) views.Add(Instantiate(piecePrefab, transform));
        while (views.Count > segments.Count) { Destroy(views[^1].gameObject); views.RemoveAt(views.Count - 1); }
        for (int i = 0; i < segments.Count; i++)
        {
            views[i].index = i;
            views[i].Build(segments[i].a, segments[i].piece.def, segments[i].piece.dir, materials);
        }

        Analyze();
        Changed?.Invoke();
    }

    void Analyze()
    {
        var last = segments[^1].b;
        IsClosed = segments.Count > 1
            && Vector2.Distance(last.pos, origin.pos) < 0.02f
            && Mathf.Abs(Mathf.DeltaAngle(last.heading, origin.heading)) < 0.5f;

        CenterLength = 0f; LaneLengths[0] = LaneLengths[1] = 0f;
        foreach (var s in segments)
        {
            CenterLength += s.piece.def.CenterLength;
            for (int k = 0; k < 2; k++) LaneLengths[k] += s.piece.def.LaneLength(s.piece.dir, TrackMath.Lanes[k]);
        }

        FindOverlaps();
    }

    // Pontos da linha central a cada 0,25 célula. Dois trechos não vizinhos a menos de
    // 0,92 célula estão sobrepostos. Retas lado a lado (distância 1,0) são permitidas.
    void FindOverlaps()
    {
        overlaps.Clear();
        var samples = new List<List<Vector2>>();
        foreach (var s in segments)
        {
            int n = Mathf.Max(2, Mathf.CeilToInt(s.piece.def.CenterLength / 0.25f));
            var pts = new List<Vector2>(n + 1);
            for (int k = 0; k <= n; k++) pts.Add(TrackMath.PoseAt(s.a, s.piece.def, s.piece.dir, k / (float)n).pos);
            samples.Add(pts);
        }

        const float min = 0.92f * 0.92f;
        int count = segments.Count;
        for (int i = 0; i < count; i++)
        for (int j = i + 2; j < count; j++)
        {
            if (IsClosed && i == 0 && j == count - 1) continue;   // vizinhas pelo fechamento
            if (Touches(samples[i], samples[j], min)) { overlaps.Add(i); overlaps.Add(j); }
        }
    }

    static bool Touches(List<Vector2> a, List<Vector2> b, float minSqr)
    {
        foreach (var p in a) foreach (var q in b) if ((p - q).sqrMagnitude < minSqr) return true;
        return false;
    }
}
```

**Destaques visuais** (dentro de `Rebuild`, depois de construir as views):
- **Peça selecionada:** troque o material 0 da view por uma versão amarelada do asfalto.
- **Peças sobrepostas:** material 0 com textura listrada laranja.
- **Ponto de inserção:** uma seta amarela posicionada em `InsertPose.World(0.01f)` com rotação `InsertPose.Rotation`.

---

### 6.x Ferramentas sobre a mesa e paleta em grupos (Unity)

- **Paleta em grupos** (`BuilderPanel.PaletteGroup`): a seção PEÇAS separa as fichas em **RETAS** (curta, comprida, curtinha), **CURVAS** (longa e meia, nos dois sentidos), **CURVAS INCLINADAS** e **CRUZAMENTOS E RAMPAS** (os dois cruzamentos e as rampas: `rise ≠ 0`). Cada grupo tem um título `.pal-group` e a sua grade `.palette`. Cada ficha continua mostrando o ícone e a tecla.
- **Selo de status sobre a mesa** (`BuildTableTools`, `RefreshTableTools`): no topo, centrado na área da mesa (à direita do painel), mostra o mesmo texto do status do painel, com borda verde (fechado) ou laranja (aviso). Ele traz o botão que resolve o problema: **Fechar circuito (Q)** quando a pista está aberta e sem sobreposição, e **Mostrar** quando há peças sobrepostas (seleciona a de menor índice entre `Info.overlaps`). Só aparece na aba Construtor.
- **Barra de ações** (`.action-bar`, canto de baixo à direita): `↶` desfazer, `↷` refazer · `⇄` inverter a curva selecionada, `⟳` girar a largada, `✕` remover a selecionada (ou a última) · `⌖` enquadrar, `3D` vista inclinada (acesa quando ligada), `−`/`+` zoom (`TopDownCamera.ZoomStep(1,25)`/`(0,8)`: muda o tamanho da vista de cima ou a distância na 3D). Botões desligam quando não há o que fazer (sem desfazer/refazer, sem peça selecionada, só a largada). Cada um tem a tecla no tooltip.

Teste (Play mode, rascunho com backup e restaurado): com o 8 do rascunho mais uma reta, o selo mostrou "Há 4 peças sobrepostas" com **Mostrar** visível e **Fechar** escondido; a barra mostrou `↷` e `⇄` desligados; os grupos ficaram na ordem RETAS, CURVAS, CURVAS INCLINADAS, CRUZAMENTOS E RAMPAS. **Mostrar** selecionou a peça 0, e o `↶` da barra voltou de 27 para 26 peças.

## 7. Mesa quadriculada

`GridBoard.cs` gera a textura da grade em código: linha fina a cada célula e linha forte a cada 4 (o tamanho de uma reta comprida).

```csharp
using UnityEngine;

public class GridBoard : MonoBehaviour
{
    public TrackBuilder track;
    public int majorEvery = 4;
    public Color boardColor = new Color32(0xF3, 0xF6, 0xF0, 0xFF);
    public Color minorColor = new Color32(0xD5, 0xDC, 0xD2, 0xFF);
    public Color majorColor = new Color32(0xA6, 0xB3, 0xA4, 0xFF);

    GameObject quad;

    void Start() => Build();

    public void Build()
    {
        const int px = 32;                              // pixels por célula
        int size = px * majorEvery;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8
        };
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            bool major = x < 2 || y < 2;
            bool minor = x % px == 0 || y % px == 0;
            pixels[y * size + x] = major ? majorColor : minor ? minorColor : boardColor;
        }
        tex.SetPixels(pixels);
        tex.Apply();

        if (quad) Destroy(quad);
        quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(quad.GetComponent<Collider>());
        quad.name = "Mesa";
        quad.transform.SetParent(transform, false);
        quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);    // virado para cima
        var b = track.board;
        quad.transform.localPosition = new Vector3(b.x / 2f, -0.01f, b.y / 2f);
        quad.transform.localScale = new Vector3(b.x, b.y, 1f);

        var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.mainTexture = tex;
        mat.mainTextureScale = new Vector2(b.x / (float)majorEvery, b.y / (float)majorEvery);
        quad.GetComponent<Renderer>().sharedMaterial = mat;
    }
}
```

**Réguas de referência (colunas 1, 2, 3… e linhas A, B, C…):** faça como no HTML, em espaço de tela. Num `Label` de UI Toolkit ou num TextMeshPro, posicione cada rótulo com `Camera.WorldToScreenPoint(new Vector3(c + 0.5f, 0, borda))`. Se as células ficarem pequenas demais na tela, mostre só 1 a cada 2 ou a cada 4.

**Célula sob o mouse:** um Quad 1×1 semitransparente em `(floor(x) + 0.5, 0.005, floor(z) + 0.5)`.

---

## 8. Câmera e entrada

`TopDownCamera.cs`: arrastar com o botão direito ou do meio move a vista, a roda dá zoom no ponto do mouse.

```csharp
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Camera))]
public class TopDownCamera : MonoBehaviour
{
    public float minSize = 2f, maxSize = 40f;
    Camera cam;
    Vector3 dragOrigin;

    void Awake() => cam = GetComponent<Camera>();

    public Vector3 MouseOnTable()
    {
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float enter);
        return ray.GetPoint(enter);
    }

    void Update()
    {
        var m = Mouse.current; if (m == null) return;

        float scroll = m.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            Vector3 before = MouseOnTable();
            cam.orthographicSize = Mathf.Clamp(cam.orthographicSize * Mathf.Pow(0.9f, scroll / 120f), minSize, maxSize);
            transform.position += before - MouseOnTable();      // mantém o ponto sob o mouse
        }

        bool panPressed = m.rightButton.wasPressedThisFrame || m.middleButton.wasPressedThisFrame;
        bool panHeld = m.rightButton.isPressed || m.middleButton.isPressed;
        if (panPressed) dragOrigin = MouseOnTable();
        else if (panHeld) transform.position += dragOrigin - MouseOnTable();
    }
}
```

> O valor da roda varia por plataforma (às vezes ±120, às vezes ±1). Ajuste o divisor `120f` se o zoom ficar lento ou rápido demais.

`BuilderInput.cs`: teclado e mouse do construtor.

```csharp
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class BuilderInput : MonoBehaviour
{
    public TrackBuilder track;
    public TopDownCamera cam;

    bool draggingStart, moved;
    Vector3 grabWorld;
    Pose2 grabOrigin;

    void Update()
    {
        var kb = Keyboard.current; var m = Mouse.current;
        if (kb == null || m == null) return;

        bool ctrl = kb.ctrlKey.isPressed;
        if (ctrl && kb.zKey.wasPressedThisFrame) { if (kb.shiftKey.isPressed) track.Redo(); else track.Undo(); }
        else if (ctrl && kb.yKey.wasPressedThisFrame) track.Redo();
        else if (!ctrl)
        {
            if (kb.digit1Key.wasPressedThisFrame) track.Add(track.shortStraight, 0);
            if (kb.digit2Key.wasPressedThisFrame) track.Add(track.longStraight, 0);
            if (kb.digit3Key.wasPressedThisFrame) track.Add(track.curve, -1);
            if (kb.digit4Key.wasPressedThisFrame) track.Add(track.curve, 1);
            if (kb.digit5Key.wasPressedThisFrame) track.Add(track.halfCurve, -1);
            if (kb.digit6Key.wasPressedThisFrame) track.Add(track.halfCurve, 1);
            if (kb.fKey.wasPressedThisFrame) track.FlipSelected();
            if (kb.rKey.wasPressedThisFrame) track.RotateStart();
            if (kb.deleteKey.wasPressedThisFrame) track.RemoveSelected();
            if (kb.backspaceKey.wasPressedThisFrame) { if (track.selected > 0) track.RemoveSelected(); else track.RemoveLast(); }
            if (kb.escapeKey.wasPressedThisFrame) track.Select(-1);
            if (kb.spaceKey.wasPressedThisFrame) track.Playing = !track.Playing;
        }

        // Clique: seleciona a peça. Arrastar a largada move a pista inteira, encaixando na grade.
        bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        if (m.leftButton.wasPressedThisFrame && !overUI)
        {
            Ray ray = Camera.main.ScreenPointToRay(m.position.ReadValue());
            int hitIndex = -1;
            if (Physics.Raycast(ray, out var hit) && hit.collider.TryGetComponent(out TrackPieceView v)) hitIndex = v.index;
            draggingStart = hitIndex == 0;
            moved = false;
            grabWorld = cam.MouseOnTable();
            grabOrigin = track.origin;
            if (!draggingStart) track.Select(hitIndex);
        }
        else if (draggingStart && m.leftButton.isPressed)
        {
            Vector3 d = cam.MouseOnTable() - grabWorld;
            var o = TrackMath.SnapStart(new Pose2(grabOrigin.pos + new Vector2(d.x, d.z), grabOrigin.heading));
            if (o.pos != track.origin.pos)
            {
                if (!moved) { track.BeginEdit(); moved = true; }   // um único "desfazer" pelo arraste todo
                track.origin = o;
                track.Rebuild();
            }
        }
        else if (draggingStart && m.leftButton.wasReleasedThisFrame)
        {
            if (!moved) track.Select(0);
            draggingStart = false;
        }
    }
}
```

> `IsPointerOverGameObject` reconhece painéis de UI Toolkit desde que a cena tenha um **EventSystem** com **Input System UI Input Module**.

---

## 9. Salvar e carregar (formato herdado do HTML)

O JSON é o mesmo que o botão **Copiar** do antigo HTML gerava. Ele não muda: as pistas salvas e as exportadas na época continuam abrindo.

No JSON, Y cresce para baixo e o ângulo cresce no sentido horário. Na Unity: **`z = altura da mesa - y`** e **`heading = -h`**.

`TrackSave.cs`:

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable] public class BoardSave  { public int w = 32, h = 20; }
[Serializable] public class OriginSave { public float x, y, h; }
[Serializable] public class PieceSave  { public string tipo; public string sentido; }

[Serializable]
public class TrackSave
{
    public string formato = "autorama-pista";
    public int versao = 1;
    public BoardSave mesa = new();
    public float escalaCm = 15f;
    public OriginSave largada = new();
    public List<PieceSave> pecas = new();

    public static string ToJson(TrackBuilder t)
    {
        var s = new TrackSave
        {
            mesa = new BoardSave { w = t.board.x, h = t.board.y },
            escalaCm = t.cellCm,
            largada = new OriginSave
            {
                x = t.origin.pos.x,
                y = t.board.y - t.origin.pos.y,
                h = TrackMath.Normalize(-t.origin.heading),
            },
        };
        for (int i = 1; i < t.pieces.Count; i++)                    // a largada não vai na lista
        {
            var p = t.pieces[i];
            s.pecas.Add(new PieceSave
            {
                tipo = p.def.id,
                sentido = p.dir < 0 ? "esquerda" : p.dir > 0 ? "direita" : null,
            });
        }
        return JsonUtility.ToJson(s, true);
    }

    public static void FromJson(TrackBuilder t, string json)
    {
        var s = JsonUtility.FromJson<TrackSave>(json);
        var byId = new Dictionary<string, PieceDefinition>
        {
            { t.shortStraight.id, t.shortStraight }, { t.longStraight.id, t.longStraight },
            { t.curve.id, t.curve }, { t.halfCurve.id, t.halfCurve },
        };

        t.board = new Vector2Int(s.mesa.w, s.mesa.h);
        t.cellCm = s.escalaCm;
        t.origin = TrackMath.SnapStart(new Pose2(new Vector2(s.largada.x, s.mesa.h - s.largada.y), -s.largada.h));
        t.pieces.Clear();
        t.pieces.Add(new PieceInstance(t.start, 0));
        foreach (var p in s.pecas)
        {
            if (!byId.TryGetValue(p.tipo, out var def)) { Debug.LogWarning($"Peça desconhecida: {p.tipo}"); continue; }
            int dir = def.kind == PieceKind.Curve ? (p.sentido == "esquerda" ? -1 : 1) : 0;
            t.pieces.Add(new PieceInstance(def, dir));
        }
        t.selected = -1;
        t.Rebuild();
    }
}
```

Para gravar em disco: `System.IO.File.WriteAllText(Path.Combine(Application.persistentDataPath, "pista.json"), TrackSave.ToJson(track))`.

**Biblioteca de pistas** (como "Minhas pistas" no HTML):
- Grave cada pista num arquivo próprio em `Application.persistentDataPath/pistas/<id>.json`.
- Use o mesmo `TrackSave`, com o campo `nome`.
- A tela de corrida lista esses arquivos com `Directory.GetFiles`, mais os exemplos que vêm no jogo (TextAssets em `Resources`).
- Na lista, mostre só as pistas fechadas como escolhíveis.
- Escolher uma pista para correr carrega uma **cópia**: a pista aberta no construtor não muda.

No `TrackSave`, acrescente `public string nome;`. O HTML já exporta esse campo.

> O desfazer/refazer do `TrackBuilder` usa esse mesmo JSON como foto do estado, então sai de graça.

---

## 10. Carrinhos e teste de volta

Cada trilho vira uma polilinha com distância acumulada. O carrinho anda por distância, o que dá velocidade constante em reta e curva.

`LanePath.cs`:

```csharp
using System.Collections.Generic;
using UnityEngine;

public class LanePath
{
    readonly List<Vector2> pts = new();
    readonly List<float> cum = new();
    public float Total => cum.Count > 0 ? cum[^1] : 0f;

    public LanePath(IReadOnlyList<Segment> segs, float offset)
    {
        for (int s = 0; s < segs.Count; s++)
        {
            var seg = segs[s];
            int n = Mathf.Max(1, Mathf.CeilToInt(seg.piece.def.CenterLength / 0.08f));
            for (int j = s == 0 ? 0 : 1; j <= n; j++)
                pts.Add(TrackMath.Offset(TrackMath.PoseAt(seg.a, seg.piece.def, seg.piece.dir, j / (float)n), offset));
        }
        cum.Add(0f);
        for (int i = 1; i < pts.Count; i++) cum.Add(cum[i - 1] + Vector2.Distance(pts[i], pts[i - 1]));
    }

    public Pose2 At(float d)
    {
        d = Mathf.Clamp(d, 0f, Total);
        int lo = 0, hi = cum.Count - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (cum[mid] <= d) lo = mid; else hi = mid; }
        float t = (d - cum[lo]) / Mathf.Max(cum[hi] - cum[lo], 1e-5f);
        Vector2 a = pts[lo], b = pts[hi], delta = b - a;
        return new Pose2(Vector2.Lerp(a, b, t), Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
    }
}
```

`CarRunner.cs`: um por carrinho, com `lane = 0` (vermelho) e `lane = 1` (azul).

```csharp
using UnityEngine;

public class CarRunner : MonoBehaviour
{
    public TrackBuilder track;
    public int lane;
    public float speed = 8f;                 // células por segundo
    public int Laps { get; private set; }

    LanePath path;
    float distance = 0.75f;                  // estacionado no grid de largada

    void OnEnable()  => track.Changed += ResetCar;
    void OnDisable() => track.Changed -= ResetCar;

    void ResetCar() { path = null; distance = 0.75f; Laps = 0; Place(); }

    void Update()
    {
        if (!track.Playing) return;
        distance += speed * Time.deltaTime;
        path ??= new LanePath(track.segments, TrackMath.Lanes[lane]);
        if (distance >= path.Total)
        {
            if (track.IsClosed) { distance -= path.Total; Laps++; }
            else distance = 0f;              // pista aberta: volta para a largada
        }
        Place();
    }

    void Place()
    {
        if (track.segments.Count == 0) return;
        path ??= new LanePath(track.segments, TrackMath.Lanes[lane]);
        var p = path.At(distance);
        transform.SetPositionAndRotation(p.World(0.05f), p.Rotation);
    }
}
```

Como os dois andam na mesma velocidade, o carrinho do trilho mais curto vai abrindo vantagem. É a mesma diferença que aparece no resumo da pista.

---

## 11. Interface (UI Toolkit)

`Builder.uxml`, só a estrutura:

```xml
<ui:UXML xmlns:ui="UnityEngine.UIElements">
  <ui:VisualElement name="side" class="side">
    <ui:Label name="status" class="status" />
    <ui:Label text="Peças" class="h2" />
    <ui:VisualElement class="palette">
      <ui:Button name="reta-curta"       text="Reta curta [1]" />
      <ui:Button name="reta-comprida"    text="Reta comprida [2]" />
      <ui:Button name="curva-esquerda"   text="Curva longa esq. [3]" />
      <ui:Button name="curva-direita"    text="Curva longa dir. [4]" />
      <ui:Button name="meia-esquerda"    text="Meia curva esq. [5]" />
      <ui:Button name="meia-direita"     text="Meia curva dir. [6]" />
    </ui:VisualElement>
    <ui:Label name="stats" />
    <ui:Button name="play" text="Testar volta" />
  </ui:VisualElement>
</ui:UXML>
```

`BuilderUI.cs`:

```csharp
using UnityEngine;
using UnityEngine.UIElements;

public class BuilderUI : MonoBehaviour
{
    public UIDocument doc;
    public TrackBuilder track;
    VisualElement root;

    void OnEnable()
    {
        root = doc.rootVisualElement;
        root.Q<Button>("reta-curta").clicked     += () => track.Add(track.shortStraight, 0);
        root.Q<Button>("reta-comprida").clicked  += () => track.Add(track.longStraight, 0);
        root.Q<Button>("curva-esquerda").clicked += () => track.Add(track.curve, -1);
        root.Q<Button>("curva-direita").clicked  += () => track.Add(track.curve, 1);
        root.Q<Button>("meia-esquerda").clicked  += () => track.Add(track.halfCurve, -1);
        root.Q<Button>("meia-direita").clicked   += () => track.Add(track.halfCurve, 1);
        root.Q<Button>("play").clicked           += () => track.Playing = !track.Playing;
        track.Changed += Refresh;
    }

    void OnDisable() => track.Changed -= Refresh;

    void Refresh()
    {
        string status = track.overlaps.Count > 0 ? $"Há {track.overlaps.Count} peças sobrepostas"
                      : track.IsClosed ? "Circuito fechado"
                      : "Pista aberta";
        root.Q<Label>("status").text = status;

        float m(float cells) => cells * track.cellCm / 100f;
        root.Q<Label>("stats").text =
            $"Linha central: {track.CenterLength:0.0} cél. ({m(track.CenterLength):0.00} m)\n" +
            $"Trilho 1: {track.LaneLengths[0]:0.0} cél. ({m(track.LaneLengths[0]):0.00} m)\n" +
            $"Trilho 2: {track.LaneLengths[1]:0.0} cél. ({m(track.LaneLengths[1]):0.00} m)\n" +
            $"Peças: {track.pieces.Count}";
    }
}
```

**Prévia "fantasma":** no `PointerEnterEvent` de cada botão, ative um `TrackPieceView` extra com o material Fantasma e chame `Build(track.InsertPose, def, dir, ...)`. No `PointerLeaveEvent`, desative.

---

### 11.x Tela inicial e paleta de cores

**Tela inicial** (`BuilderPanel.BuildStartMenu`, `ShowMenu(bool)`, `MenuOpen`): ao abrir o jogo, um cartão no meio da tela escura mostra "AUTORAMA" e quatro opções, cada uma com ícone e uma linha de explicação: **Construir**, **Correr**, **Campeonato** e **Online**. Escolher uma fecha o menu e chama `SetMode`. O botão **⌂** no topo do painel volta para o menu (não durante um campeonato online). Qualquer `SetMode` também fecha o menu, então um convite da Steam (que chama `SetMode(Online)`) passa direto. Com o menu aberto, `EditLocked` é verdadeiro: as teclas do construtor não colocam peças por trás dele. Estilos `.start*`. Só a Unity tem essa tela.

**Voltar ao menu encerra o modo:** `ShowMenu(true)` fora do construtor (e fora de uma corrida online) chama antes `SetMode(Build)`, como a saída da carreira (`CareerExit`) já fazia. O `OnMode(Build)` do `RaceController` para a simulação (`sim.Reset`), apaga o placar e a interface da corrida, põe a câmera de volta na mesa e restaura a pista do construtor; a tela dividida também sai (`UpdateSplit` exige `!panel.MenuOpen`). Antes, o ⌂ só cobria a tela: a corrida seguia andando por trás do menu, com os botões de câmera de cada quadro por cima dele. Teste (Play): `SetMode(Race)` → `ShowMenu(true)` deixa `CurrentMode = Build`, `RaceMode = false` e `MenuOpen = true`.

**Desligar a interface da corrida na troca de modo** (`RaceController.RaceUiOff`): o `OnMode` fecha o menu de câmera e, se estiverem abertos, Opções (`CloseKeys`) e Peças (`ShowShop(false)`), porque um convite da Steam troca de modo com eles na tela. Fora da corrida (`!panel.RaceMode`) chama `RaceUiOff`, que também roda em `OnlineExitRun`: limpa a pausa, desfaz a tela dividida (`LayoutSplit(0, 0)`: desliga as câmeras extras e os botões de câmera de cada quadro), esconde contagem, HUD, minimapa e menu de câmera, e apaga o semáforo 3D. Antes isso ficava só a cargo do `PlaceCars` e do `UpdateTop`, que não rodam com a pista do construtor aberta (`sim.Ready` falso): a tela dividida e a contagem ficavam presas na tela. Teste (Play, por reflexão): na Corrida com `LayoutSplit(2, 2)` e a contagem visível, `ShowMenu(true)` deixa `splitPanes = 0`, 1 câmera ativa e contagem, menu de câmera e minimapa em `None`.

**Paleta de cores** (topo de `UI/Construtor.uss`): todas as cores repetidas viraram variáveis num bloco `:root`, e o resto do arquivo usa `var(--nome)`. São 21 cores e 173 trocas; a aparência não muda. Principais: `--texto` (229, 235, 227), `--texto-fraco` (148, 161, 151), `--destaque` (245, 194, 27, o amarelo), `--alerta` (240, 122, 58), `--ok` (61, 190, 116), `--trilho-a` (240, 74, 63), `--trilho-b` (80, 137, 242), `--fundo` / `--fundo-vidro` / `--fundo-painel` (22, 28, 25 com 1 / 0,94 / 0,97), `--borda*`. Para mudar o visual, mexa só nesse bloco. As cores calculadas em C# (barra de derrapagem, cor dos pilotos) continuam no código.

Teste (Play mode): o cartão abre centrado (560 × 351); as cores resolvidas batem com as variáveis (título 0,961/0,761/0,106 = `--destaque`; painel 0,086/0,110/0,098 com 0,97 = `--fundo-painel`). Clicar **Correr** fecha o menu e vai para a aba Corrida; `ShowMenu(true)` reabre. Ao abrir o jogo: `MenuOpen = true` e `EditLocked = true`; `SetMode(Online)` (o caminho do convite) fecha o menu.

## 12. Montando a cena

1. **Mesa:** GameObject vazio com `GridBoard`.
2. **Pista:** GameObject vazio com `TrackBuilder`. Ligue as 5 peças, o prefab e os 6 materiais na ordem.
3. **Câmera:** `TopDownCamera` na Main Camera.
4. **Entrada:** GameObject com `BuilderInput`, ligado à pista e à câmera.
5. **Carrinhos:** dois prefabs (um cubo de 0,46 × 0,1 × 0,22 já serve), cada um com `CarRunner`, `lane` 0 e 1.
6. **UI:** `UIDocument` com o `Builder.uxml` e `BuilderUI`. Crie também um **EventSystem**.
7. Dê Play, aperte `2 2 4 4 2 2 1 4 4` e a pista deve fechar num oval. A volta precisa de uma reta curta a mais para compensar a base de largada.

### Pista de exemplo (a mesma do HTML)

Depois da largada: reta comprida, meia curva esq., meia curva dir., curva longa dir., curva longa dir., reta comprida, meia curva esq., meia curva dir., reta curta, curva longa dir., curva longa dir. Fecha certinho. O trilho 1 sai cerca de 3,1 células mais longo, porque todas as curvas de 90° viram para a direita.

---

## 13. Ordem sugerida

1. `TrackMath` + teste da curva (seção 4). Sem isso nada encaixa.
2. `PieceDefinition` + `TrackPieceView` só com o asfalto. Veja uma peça aparecer.
3. `TrackBuilder` com Add e Rebuild, pelo teclado.
4. Grade e câmera.
5. Seleção, remover, inverter, girar e arrastar a largada.
6. Fechamento e sobreposição.
7. Desfazer, salvar e carregar.
8. Trilhos, fendas, zebras e bandeirada.
9. Carrinhos.
10. UI e prévia fantasma.

## 14. Próximos passos

- **Ponte sobre ponte:** o modelo já aceita nível 2. Falta um exemplo que use.
- **Curvas de outros raios:** basta criar novos assets de `PieceDefinition`. O código não muda.
- Feitos depois: cruzamento (seção 18), fechar o circuito sozinho (seção 17) e o campeonato com baterias trocando de trilho (seção 19).

---

## 15. Modo corrida

A aba **Corrida** do `index.html` já roda esse modelo: dá para jogar com duas pessoas no mesmo teclado ou no mesmo celular. Esta seção explica a lógica e como levar para a Unity.

### 15.1 O controle: um botão que vira acelerador

Cada jogador tem **dois botões**: Acelerar e Recolocar.

| Ação | Efeito |
|---|---|
| Segurar Acelerar | O acelerador `T` sobe de 0 a 1, linear, em `rampTime` (0,5 s por padrão). |
| Soltar Acelerar | `T` volta a 0 **na hora**, e o carrinho freia. |
| Recolocar | Só funciona com o carrinho fora da pista. Devolve o carrinho ao trilho. |

```
T = segurando ? min(1, tempoSegurando / rampTime) : 0
```

Isso cria três jeitos de pilotar:
- **Reta:** segura direto até 100%.
- **Antes da curva:** solta para frear. Saber onde soltar é a habilidade principal.
- **Dentro e na saída da curva:** segura de novo. Como `T` recomeça do zero e sobe aos poucos, a potência volta suave. Toques curtos mantêm uma velocidade média.

A rampa é o que dá controle fino a um botão de liga e desliga. Com `rampTime` curto, o jogo fica nervoso. Com `rampTime` longo, fica fácil e lento.

### 15.1.1 Acelerador dosado: controle (gamepad) e tecla de meia (só Unity)

Pedido dos jogadores: poder segurar meia aceleração numa curva em vez de ficar batucando a tecla. Cada carrinho ganhou **`CarState.gas`** (0–1): até onde o acelerador vai enquanto está segurando.

```csharp
if (c.held && c.finish == null)
{
    c.hold += dt;
    float g = Mathf.Clamp01(c.gas);
    c.T = c.T > g ? g : Mathf.Min(g, Mathf.Min(1f, c.hold / set.ramp));   // sobe no ritmo de sempre, desce na hora
}
```

Com `gas = 1` (teclado A/L, IA) é exatamente a conta antiga: **a física e os recordes não mudam**. A IA fica sempre com `gas = 1`.

De onde vem o nível (`RaceController.GasLevel`, o maior dos quatro):

| Entrada | Jogador 1 | Jogador 2 | Nível |
|---|---|---|---|
| Tecla de acelerar | **A** | **L** | 100% (padrões e trocáveis: seção 36) |
| Tecla de meia | **S** | **K** | `halfGas` (ajuste "Meia aceleração (tecla de meia)", 20–90%, padrão **60%**; em `RaceSettings`, não mexe nas regras do campeonato) |
| Gatilho direito do controle | 1º controle conectado | 2º controle | analógico, com zona morta de 6%: `(v − 0,06) / 0,94` |
| Botão ACELERAR da tela | toque/clique | toque/clique | 100% (não ficou analógico: o arrastar com o mouse foi descartado) |

No controle, **A/✕** recoloca e **Start** larga (como Enter). Os controles seguem o `KeySet` (19.3): com um humano só na bateria, o 1º controle e as teclas do jogador 1 pilotam em qualquer trilho. O botão ACELERAR de cada jogador mostra as teclas e "controle" quando há um controle para ele: `ACELERAR  A  ·  ½ S  ·  controle`. As teclas de cada jogador são configuráveis (seção 36).

**Online:** cada um pilota o seu carrinho com A/L/Espaço (100%), Q/O (meia) ou o gatilho de qualquer controle ligado. O visitante manda o nível na mensagem `in` como **`gp`** (inteiro 1–100), quando o botão muda, quando o nível anda 3 pontos ou mais, ou a cada 0,25 s. O host guarda em `remoteGas` e aplica no `RaceSim`. O snapshot leva `gp` de cada carrinho (`NetCar.gp`), para a predição do visitante usar o nível certo do adversário. `gp = 0` (campo ausente, cliente antigo) vale 100%, por isso o protocolo continua na versão 1. O servidor repassa `gp` limitado a 1–100 (ausente → 100); a Steam repassa a mensagem inteira.

Testes:
- **Física** (`script eval`, oval, sem cena): acelerador no fundo, 0,26 s depois `T = 0,520` (a conta antiga dá 0,52); meia (`gas 0,5`) estabiliza em **v = 7,00 cél/s** (metade de 14), no trilho; com o gatilho a 80% o carrinho sai na curva do oval (11,2 cél/s passa do limite dela).
- **Controles** (Play mode, dois gamepads virtuais com `InputSystem.AddDevice`): gatilho a 50% no 1º → `GasLevel` do trilho 1 = **0,468**; 100% no 2º → trilho 2 = **1,000**; os dois botões mostram "controle". Com o Editor em segundo plano a Unity não entrega a entrada dos controles ao jogo nos quadros do `Step`, então o carro andando com o gatilho precisa ser visto com o Editor em foco.
- **Servidor** (`npm test`): `in` sem `gp` chega com 100; `gp 55` chega 55; `gp 900` chega 100.

### 15.2 O motor

O carrinho não obedece `T` na hora: ele **persegue** a velocidade `T × vMax`, como um motor elétrico de autorama.

```
se T > 0:  a = accel × (T × vMax − v)          // acelera ou alivia até o alvo
se T = 0:  a = −(brake × v + brakeFixed)        // freio de motor ao soltar
v = max(0, v + a × dt)
distância += v × dt
```

| Parâmetro | Padrão | Efeito |
|---|---|---|
| `vMax` | 17 cél/s | Velocidade de reta com o acelerador no fundo (era 14; o grip foi de 29 para 43 ≈ 29 × (17/14)², para as curvas aguentarem na mesma proporção. `RaceSettings.Load` troca quem ainda tinha 14/29 ou 17/38 salvo) |
| `accel` | 3,5 /s | Quão rápido o motor responde |
| `brake`, `brakeFixed` | 1,8 /s e 0,5 cél/s² | Força do freio ao soltar |

### 15.3 Derrapar e sair da pista (a parte difícil)

Numa curva de raio `r`, o carrinho sente uma força lateral `v² / r`. O pneu e a guia aguentam até `grip`. Daí sai a velocidade limite de cada curva:

```
vLimite = √(grip × r)
```

Com `grip = 29` e as curvas de raio 2,5:
- o trilho de dentro (r = 2,25) segura **8,1 cél/s**;
- o de fora (r = 2,75) segura **8,9 cél/s**.

Os dois ficam em torno de 60% da velocidade de reta. Numa curva à direita, o trilho 2 fica por dentro e é o mais lento. Na curva seguinte, para a esquerda, a situação inverte.

**Passar do limite não derruba na hora.** Se o carrinho voasse no primeiro décimo de segundo acima do limite, o jogo pareceria injusto. Por isso existe um acumulador de **derrapagem** (`slip`, de 0 a 1):

```
excesso = (v² × |curvatura|) / grip − 1
se excesso > 0:  slip += excesso × slipGain × dt     // passou do limite: enche
senão:           slip −= slipDecay × dt               // dentro do limite: esvazia
se slip ≥ 1:     sai da pista
```

- Passar um pouco do limite numa curva curta enche a barra, mas não derruba. O jogador vê a traseira escorregar e solta a tempo.
- Passar muito, ou por uma curva longa (duas curvas de 90° seguidas), derruba.
- Com `slipGain = 3` e `slipDecay = 3`, uma curva de 90° (trilho de dentro) a **110%** do limite enche a barra até 25%, a **120%** até 48% e a **130%** até 70%. Em 180° seguidos, 120% chega a 96% e 130% derruba.
- Até a versão anterior era `slipGain = 6`, `slipDecay = 1,5`. Entrando a 50% e acelerando no fundo no meio de um grampo de 180°, o carrinho saía a 2°–10° do fim: o motor (`ACCEL 3.5`) passa do limite em ~0,1 s e a barra enchia rápido demais e se arrastava para a peça seguinte. Com os valores novos, o mesmo caso termina a curva com a barra em 53–65%. Acelerar faltando 135° ainda derruba (a 166°–175°).

**O carrinho "roda" antes de sair.** No autorama, o carrinho gira em volta da **guia**, a lâmina na frente que fica presa na fenda. A frente fica no trilho e a traseira escorrega para fora da curva:

```
guia         = pontoNoTrilho + direção(ângulo) × pin            // pin = 0,22 célula
ânguloCarro  = ângulo + lado × slip^1.4 × yawMax                 // yawMax = 38°
centroCarro  = guia − direção(ânguloCarro) × pin
```

Assim a barra de derrapagem aparece no próprio carrinho: quanto mais cheia, mais de lado ele anda. O expoente 1,4 deixa uma derrapagem pequena quase invisível e faz a rodada final ser rápida.

**Saindo da pista:** com `slip` em 1, o carrinho larga a fenda:
- Sai pela **tangente** do trilho, com mais 35% da velocidade empurrando para fora da curva.
- Gira no sentido da curva, a `220 + 30 × v` graus por segundo.
- Velocidade e giro caem aos poucos (atrito) até ele parar.
- Guarda a distância em que saiu (`exitS`).

**Recolocar** (o segundo botão) faz o papel do fiscal de pista:
- O carrinho volta para `exitS − 0,4`, um pouco antes de onde saiu, para não entrar embalado no mesmo ponto.
- O retorno é uma animação de `set.reslotTime` segundos (0,5 s por padrão; era 0,3), da posição na mesa até o trilho. Na corrida livre dá para mudar em **Ajustes avançados > Tempo para recolocar** (0,1 a 1,5 s); o campeonato guarda o valor nas regras (`ChampRules.reslot`) e o online manda nas regras do `start` (`reslot`, conferido entre 0,1 e 1,5 pelo servidor e pelo host Steam; cliente antigo sem o campo = 0,3 s).
- Ele volta parado, com `v = 0` e `slip = 0`.
- O castigo é o tempo perdido. Não precisa de mais nada.

### 15.4 Teste da afinação (simulação da pista de exemplo, 5 voltas)

| Estratégia | Melhor volta | Saídas |
|---|---|---|
| Acelerador sempre no fundo | 10,7 s | 30 (6 por volta) |
| Solta antes das curvas, alvo 95% do limite | 4,9 s | 0 |
| Solta antes das curvas, alvo 120% do limite | 4,1 s | 0 |
| Solta antes das curvas, alvo 140% do limite | 7,3 s | 15 |
| Toques de 0,3 s, sem olhar a pista | 10,2 s | 0 |

A curva de risco funciona:
- Arriscar um pouco acima do limite é o jeito mais rápido.
- Arriscar demais custa caro.
- Acelerar no fundo e ir recolocando perde de longe.

O trilho 2 é cerca de 3 células mais curto nessa pista, e por isso vence com a mesma pilotagem. Daí a ideia de baterias trocando de trilho (seção 14).

### 15.5 Na Unity

**Curvatura no `LanePath`.** Guarde a curvatura de cada ponto: `+1/raio` em curva à direita, 0 em reta. No construtor do `LanePath` (seção 10), dentro do laço por segmento, antes do `for` interno:

```csharp
var def = seg.piece.def;
float kap = def.kind == PieceKind.Curve ? seg.piece.dir / (def.radius - seg.piece.dir * offset) : 0f;
```

E, junto de cada `pts.Add(...)`, faça `ks.Add(kap);`. No resto da classe:

```csharp
readonly List<float> ks = new();

public float CurvatureAt(float dist) => ks[IndexAt(dist)];

int IndexAt(float dist)
{
    dist = Mathf.Repeat(dist, Total);
    int lo = 0, hi = cum.Count - 1;
    while (hi - lo > 1) { int mid = (lo + hi) / 2; if (cum[mid] <= dist) lo = mid; else hi = mid; }
    return hi;
}
```

Em `At`, troque `Mathf.Clamp(d, 0f, Total)` por `Mathf.Repeat(d, Total)` para o carrinho poder dar voltas.

**Entrada (Input System).** Crie um Input Actions com quatro ações do tipo Button:
- `P1/Acelerar` (tecla A, botão sul do gamepad 1)
- `P1/Recolocar` (S)
- `P2/Acelerar` (L)
- `P2/Recolocar` (K)

No celular, dois botões grandes de UI com `PointerDownEvent` e `PointerUpEvent` fazem o mesmo papel.

`SlotCar.cs`, que substitui o `CarRunner` no modo corrida:

```csharp
using UnityEngine;
using UnityEngine.InputSystem;

public class SlotCar : MonoBehaviour
{
    public enum State { OnSlot, Off, Returning }

    [Header("Pista")]
    public TrackBuilder track;
    public int lane;                                   // 0 = trilho 1, 1 = trilho 2
    [Header("Controle")]
    public InputActionReference gasAction, reslotAction;
    [Header("Motor")]
    public float vMax = 14f, rampTime = 0.5f, accel = 3.5f, brake = 1.8f, brakeFixed = 0.5f;
    [Header("Aderência")]
    public float grip = 29f, slipGain = 6f, slipDecay = 1.5f, yawMax = 38f, pin = 0.22f;

    public State CurrentState { get; private set; } = State.OnSlot;
    public float Throttle { get; private set; }            // 0..1, para a barra da UI
    public float Speed { get; private set; }
    public float Slip { get; private set; }                // 0..1, para a barra da UI
    public float Distance { get; private set; } = 0.75f;   // só cresce: serve para contar voltas
    public bool CanDrive { get; set; }                     // o RaceManager libera na luz verde
    public int Exits { get; private set; }
    public float LapLength => path?.Total ?? 1f;

    LanePath path;
    float hold, side = 1f, exitDistance;
    Vector2 flyPos, flyVel;
    float flyHeading, flySpin;
    Pose2 returnFrom;
    float returnT;

    void OnEnable()  { gasAction.action.Enable(); reslotAction.action.Enable(); track.Changed += ResetCar; }
    void OnDisable() { track.Changed -= ResetCar; }

    public void ResetCar()
    {
        path = new LanePath(track.segments, TrackMath.Lanes[lane]);
        Distance = 0.75f; Speed = 0; Slip = 0; Exits = 0; CurrentState = State.OnSlot;
        Place(SlotPose());
    }

    void Update()
    {
        if (path == null) ResetCar();
        float dt = Time.deltaTime;

        // 1. Acelerador: sobe enquanto segura, zera ao soltar.
        if (gasAction.action.IsPressed()) { hold += dt; Throttle = Mathf.Min(1f, hold / rampTime); }
        else { hold = 0; Throttle = 0; }

        if (reslotAction.action.WasPressedThisFrame()) Reslot();

        switch (CurrentState)
        {
            case State.OnSlot:    Drive(dt); Place(SlotPose()); break;
            case State.Off:       Fly(dt); break;
            case State.Returning: Return(dt); break;
        }
    }

    void Drive(float dt)
    {
        // 2. Motor. Antes da luz verde e depois da bandeirada, conta como acelerador solto.
        float t = CanDrive ? Throttle : 0f;
        float a = t > 0 ? accel * (t * vMax - Speed) : -(brake * Speed + brakeFixed);
        Speed = Mathf.Max(0f, Speed + a * dt);
        Distance += Speed * dt;

        // 3. Derrapagem
        float k = path.CurvatureAt(Distance);
        if (k != 0) side = Mathf.Sign(k);
        float excess = Speed * Speed * Mathf.Abs(k) / grip - 1f;
        Slip = excess > 0 ? Slip + excess * slipGain * dt : Mathf.Max(0f, Slip - slipDecay * dt);
        if (Slip >= 1f) Deslot();
    }

    // Pose no trilho, girando em volta da guia conforme derrapa.
    Pose2 SlotPose()
    {
        Pose2 q = path.At(Distance);
        // Na Unity o ângulo cresce para a esquerda: numa curva à direita (side +1) o ângulo diminui.
        float heading = q.heading - side * Mathf.Pow(Slip, 1.4f) * yawMax;
        Vector2 guide = q.pos + TrackMath.Dir(q.heading) * pin;
        return new Pose2(guide - TrackMath.Dir(heading) * pin, heading);
    }

    void Deslot()
    {
        Pose2 body = SlotPose(), q = path.At(Distance);
        Vector2 tangent = TrackMath.Dir(q.heading);
        Vector2 outward = TrackMath.Dir(q.heading + side * 90f);   // para fora da curva
        flyPos = body.pos;
        flyHeading = body.heading;
        flyVel = (tangent + outward * 0.35f) * Speed;
        flySpin = -side * (220f + Speed * 30f);                       // gira no sentido da curva
        exitDistance = Distance;
        Speed = 0; Slip = 0; Exits++;
        CurrentState = State.Off;
    }

    void Fly(float dt)
    {
        flyVel *= Mathf.Exp(-2.4f * dt);
        flySpin *= Mathf.Exp(-2.8f * dt);
        flyPos += flyVel * dt;
        flyHeading += flySpin * dt;
        Place(new Pose2(flyPos, flyHeading));
    }

    void Reslot()
    {
        if (CurrentState != State.Off) return;
        returnFrom = new Pose2(flyPos, flyHeading);
        Distance = Mathf.Max(0.75f, exitDistance - 0.4f);
        returnT = 0;
        CurrentState = State.Returning;
    }

    void Return(float dt)
    {
        returnT += dt / Mathf.Max(0.05f, set.reslotTime);
        Pose2 to = SlotPose();
        float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(returnT));
        Place(new Pose2(Vector2.Lerp(returnFrom.pos, to.pos, e), Mathf.LerpAngle(returnFrom.heading, to.heading, e)));
        if (returnT >= 1f) { CurrentState = State.OnSlot; Speed = 0; Slip = 0; }
    }

    void Place(Pose2 p) => transform.SetPositionAndRotation(p.World(0.05f), p.Rotation);
}
```

> Na primeira vez que rodar, confira os sinais. Numa curva à direita, a traseira tem que escorregar para a **esquerda** e o carrinho tem que voar para a **esquerda**. Se ele sair para dentro da curva, inverta o sinal de `outward`. Se girar ao contrário, inverta o de `flySpin`.

**Alternativa com a física da Unity:** em `Deslot`, troque o `Rigidbody` do carrinho de kinematic para dinâmico e passe `linearVelocity` (ou `velocity`, antes do Unity 6) e `angularVelocity`. A mesa precisa de um `PhysicsMaterial` com atrito alto. Fica mais vistoso, porque o carrinho bate nas peças e capota, mas é mais difícil de afinar. A versão manual acima é a mesma do HTML.

### 15.6 Largada, voltas e vitória

`RaceManager.cs`:

```csharp
using UnityEngine;

public class RaceManager : MonoBehaviour
{
    public TrackBuilder track;
    public SlotCar[] cars;                 // os 2 carrinhos
    public int laps = 5;
    public float countdown = 2.4f;         // três luzes vermelhas, depois verde
    const float FinishLine = 1.325f;       // bandeirada, medida desde o início da largada

    public float RaceTime { get; private set; }
    public int Lights { get; private set; }        // 1..3 vermelhas; -1 = verde
    public int Winner { get; private set; } = -1;
    public bool Running { get; private set; }
    public readonly int[] lapsDone = new int[2];
    public readonly float[] lastLap = new float[2], bestLap = new float[2];

    readonly int[] crossings = new int[2];
    readonly float[] lapStart = new float[2];

    public void StartRace()
    {
        if (!track.IsClosed) return;
        for (int k = 0; k < cars.Length; k++)
        {
            cars[k].ResetCar(); cars[k].CanDrive = false;
            crossings[k] = -1; lapStart[k] = 0; lapsDone[k] = 0; lastLap[k] = 0; bestLap[k] = 0;
        }
        Winner = -1; RaceTime = -countdown; Running = true;
    }

    void Update()
    {
        if (!Running) return;
        RaceTime += Time.deltaTime;
        if (RaceTime < 0)
        {
            Lights = Mathf.Min(3, Mathf.FloorToInt((RaceTime + countdown) / (countdown / 3f)) + 1);
            return;
        }
        if (Lights != -1) { Lights = -1; foreach (var c in cars) c.CanDrive = true; }

        for (int k = 0; k < cars.Length; k++)
        {
            var car = cars[k];
            if (car.CurrentState != SlotCar.State.OnSlot || lapsDone[k] >= laps) continue;
            int cr = Mathf.FloorToInt((car.Distance - FinishLine) / car.LapLength);
            if (cr <= crossings[k]) continue;
            crossings[k] = cr;
            if (cr < 1) continue;                      // passar a linha logo após largar não conta

            lastLap[k] = RaceTime - lapStart[k];
            lapStart[k] = RaceTime;
            lapsDone[k] = cr;
            if (bestLap[k] == 0 || lastLap[k] < bestLap[k]) bestLap[k] = lastLap[k];
            if (cr >= laps)
            {
                if (Winner < 0) Winner = k;
                car.CanDrive = false;                  // cruzou: solta o acelerador e freia
            }
        }
    }
}
```

`Distance` só cresce: ele não volta a zero a cada volta. Por isso o carrinho recolocado um pouco atrás da linha não conta a mesma volta duas vezes.

### 15.7 Interface de corrida

Por jogador, o mínimo:
- **Botão Acelerar** grande, com a barra de `Throttle` dentro dele. A barra mostra que segurar mais dá mais força.
- **Barra de velocidade** (`Speed / vMax`).
- **Barra de derrapagem** (`Slip`): verde até 45%, amarela até 75%, vermelha acima. É o aviso de que vai sair.
- **Botão Recolocar:** desligado no trilho, piscando quando o carrinho está fora.
- **Placar:** voltas, última volta, melhor volta e número de saídas.

No meio da tela, as **três luzes** da largada e o **aviso de vitória**.

**Placar sobre a mesa** (Unity, `RaceController.UpdateHud`): acima das luzes, uma ficha por carrinho com posição, a bolinha na cor do carrinho (a mesma borda do controle, então no campeonato é a cor do piloto), o nome, `Volta n/N` (ou "Chegou") e a melhor volta. O líder tem borda amarela. Quem lidera (`Leader()`): quem chegou antes; senão quem tem mais voltas; senão quem está mais adiante (`s`). Na vitória, a posição vira 🏁. A ficha some no grid (`Idle`) e quando a pista não é um circuito fechado. Estilos `.hud*` no fim de `UI/Construtor.uss`.

**Painel recolhido na corrida** (`RaceController.SideForPhase`, chamado quando a fase muda, offline e online): na largada (`Countdown`/`Running`) o painel lateral se recolhe para a mesa ficar inteira; ao voltar ao grid ou terminar, ele volta. Só devolve se foi a largada que recolheu (`sideAutoHidden`): se o jogador já estava com o painel fechado, ele continua fechado; e o `Tab` abre o painel no meio da prova. `BuilderPanel.SideVisible` e `SetSideFromRace(bool)` expõem isso.

**Contagem grande** (`UpdateCountdown`): no meio da mesa, um número de 140 px acompanha as luzes vermelhas, cada um por `RaceSim.Count / 3` = 0,8 s: `3`, `2`, `1`. Na luz verde aparece `VAI!` em verde, que some em 0,8 s. Cada número entra em escala 1,35× e encolhe para 1× no primeiro terço do seu tempo. Elemento `.cd-box` (absoluto, ocupa a mesa, `left` = largura do painel) com `.cd-text` / `.cd-text--go`.

**Resultado da prova** (`SetResult` → `DrawResult`): quando a prova acaba, o aviso de vitória ganha uma tabela com as duas posições (ordem de `Leader()`), cada uma com bolinha, nome, tempo total (ou "não terminou"), melhor volta e saídas; o vencedor tem borda amarela. Embaixo, os botões:

- corrida livre: **Correr de novo (Enter)** (`StartRace`) e **Trocar pista** (abre o painel lateral);
- campeonato offline: **Salvar e seguir (Enter)** (`ChampEnter` → `ChampSave`); some quando o campeonato acaba;
- online: só a tabela, sem botões (quem comanda é o host, pela tela do campeonato).

A tabela só é redesenhada quando algo muda (assinatura com vencedor, chegadas, saídas e aba). Estilos `.res-*`.

Teste (Play mode): `StartRace()` + 10 quadros → fase `Countdown`, `t = 0,20`, contagem "3" visível no centro. Prova inteira com os dois robôs (qualidade 90, `sim.Step(0.02)`) → "Trilho 2 venceu", tabela "1º JOGADOR 2 16,00 s melhor 5,10 s 0 saídas / 2º JOGADOR 1 16,36 s melhor 5,10 s 0 saídas", botões visíveis, painel lateral de volta.

Teste (Play mode, `script eval`): `StartRace()` + 200 quadros → painel fechado, placar "1º JOGADOR 1 Volta 1/3 · 2º JOGADOR 2 Volta 1/3"; `sim.Reset()` → painel aberto, placar escondido.

### 15.7.1 Modos de câmera na corrida

A câmera fica num **menu no canto superior direito da mesa** (só nas abas Corrida e Campeonato e na corrida online). O botão mostra o modo atual (`Câmera: Transmissão de TV ▾`); clicar abre a lista com os 4 modos, a tela dividida (seção 15.7.2), o alvo (*Seguir*, na Perseguição e na Primeira pessoa) e a distância.

| Modo (menu) | `RaceViewMode` | O que faz |
|---|---|---|
| **Transmissão de TV** | `Tv` (5) | Padrão. Câmeras fixas em volta da mesa, em perspectiva, que giram e dão zoom acompanhando o carrinho seguido. |
| **Perseguição** | `ThirdPerson` (2) | Atrás e acima do carrinho (~28°), olhando para o trilho à frente. |
| **Primeira pessoa** | `FirstPerson` (4) | Dentro do carrinho; quando ele roda ou sai da pista, corta para a Perseguição. |
| **De cima** | `TopFollow` (6) | A 3D do construtor centrada nos carrinhos dos jogadores; botão direito gira, a roda aproxima. |

**Teclas 1 a 4** escolhem o modo na ordem do menu (TV, Perseguição, Primeira pessoa, De cima), também no online; o menu mostra o número antes do nome (`RaceController.CamKeys`). Não valem na tela dividida (cada jogador tem o seu botão), nem digitando ou com a tela de teclas aberta. No construtor, os números continuam escolhendo peças: as teclas só agem com `panel.RaceMode`.

Os modos antigos *3D* (1) e *Dinâmica* (3) saíram da corrida (eram ruins de assistir: parados, ou ortográficos com o zoom aberto demais). Um `cameraMode` salvo com esses valores vira Transmissão de TV em `ApplyCameraSettings`. O valor 0 (a *De cima* antiga, livre) vira `TopFollow`. Uma tentativa de vista centrada no meio da pista foi descartada: o centro tem de ser o jogador.

**De cima** (`TopDownCamera.ApplyTopFollow`, `TopFollowInput`):

- **Quem fica na tela** (`SetFollowCars`, a cada quadro em `PlaceCars`): offline, todos os carrinhos de gente (`sim.aiSkill[k] == 0` e presentes); online, só o seu (`MyLane()`). Sem nenhum (só robôs), todos.
- **Centro:** o meio do retângulo desses carrinhos, com lerp `FollowCenterRate 10` (sem tranco).
- **Faixa livre:** o centro aparece no meio da faixa entre os HUDs, não no meio da tela: a câmera mira pelo raio da altura `(SafeY0 + SafeY1)/2` do viewport. Faixa livre: x `0,06–0,94`, y `0,24–0,90` (y de baixo para cima; o placar fica em cima e os painéis dos jogadores embaixo).
- **Distância:** a da roda (`followDist`, em células × escala da pista, de `3` a `120`; começa em 14), aumentada em passos de ×1,12 até todos os carrinhos seguidos caberem na faixa livre (`WorldToViewportPoint`). Afasta rápido (`FollowOut 8`) e aproxima devagar (`FollowIn 1,5`).
- **Mouse:** botão direito gira (yaw livre, pitch `18°–89°`, começa em 52° como a 3D do construtor); a roda muda `followDist`. Lente `fieldOfView 32°`. Não há pan: o centro é sempre o jogador.

**Transmissão de TV** (`TopDownCamera.BuildTvSpots`, `ApplyTv`):

- **Contorno:** `RaceController.FrameTrackForCamera` amostra o trilho 1 a cada 0,25 e manda o retângulo (x, z), a altura máxima e `sim.Scale` para `SetTrackFrame`. Recalcula quando o caminho muda (`framedPath`).
- **Postos:** 8 câmeras (4 cantos e o meio de cada lado), afastadas do contorno `TvMargin 2 × escala + 8%` do maior lado, na altura `topo + clamp(0,22 × maior lado, 3 × escala, 14 × escala)`.
- **Quem segue:** o carrinho de `CamFocusCar()` (o seu no online, o humano sozinho contra robôs); sem foco, o **líder** (`LeaderCar()`, maior `s`).
- **Corte:** fica no posto atual e só corta (sem transição) para o mais perto quando ele está `TvSwitch 1,35×` mais perto e o atual já durou `TvHold 2,5 s`.
- **Enquadramento:** olha para o carrinho com lerp `TvLookRate 8`; o campo de visão mostra `TvFrame 2,2 × escala × distância` de meia altura (entre 8° e 60°), suavizado com taxa 4.

**Perseguição** (`TopDownCamera.ApplyThirdPerson`):

- **Posição:** `carro − chaseFwd × (3,4 + recuo)u + cima × 1,6 × (1 + recuo/3,4)u` (~25° de cima, parado ou andando; era `1,2u` fixo, ~19° parado e ~13° na velocidade máxima, deitada demais), com `u = distância` do slider. **Recuo com a velocidade:** desligado (`ChaseSpeedBack 0`; o recuo mudava o enquadramento ao acelerar). No lugar, um zoom leve: o campo de visão vai de 55° a 49° na velocidade máxima (`ChaseZoom 6`, lerp `ChaseSpeedRate 1,5`), sem mexer na posição nem no ângulo. Antes: `ChaseSpeedBack 0,5 × v/vmax` (era 1,6) do carrinho (`vmax × Speed × setup.Top`; 0 fora do trilho), vindo de `SetCarTrack(k, noTrilho, derrapagem, speed01)`, com lerp lento `ChaseSpeedRate 1,5`: parado, 3,4 atrás; no máximo, 3,9. Parado o carrinho ficava bom, mas andando a câmera grudava nele. Lerp `ChasePosRate 6` só no deslocamento câmera − carrinho (`chaseOffset`), não na posição: antes ela seguia a posição absoluta e ficava v/6 para trás, muito longe e baixa no talo. Campo de visão 55°. Não multiplica pela escala da pista: o carrinho tem o mesmo tamanho em todas, e com `3,2 × escala` ele sumia na pista de 6 (9,6 atrás e 5,1 acima). Era `3,2u + 1,7u` antes.
- **Ponto olhado:** `RaceController` manda a cada quadro o ponto do trilho `CamAhead 2,2` à frente (`SetCarAhead`). A câmera olha um ponto a `ChaseLookDist 4` × `distanceScale` à frente do carrinho, na direção que vira `ChaseLookAhead 0,55` do rumo do trilho para esse ponto (lerp `ThirdLookRate 12`). Como o ponto olhado escala junto com a câmera, o ângulo de cima fica em ~12° em qualquer distância (antes, na distância 0,4, ele ia a 41° e as faixas abriam em leque). Fora do trilho (`offSlot`), olha só o carrinho.
- **Direção:** `chaseFwd` segue a **tangente** do trilho no carrinho (corda entre `s − CamBehind` e `s + CamBehind`, `CamBehind 0,05`, mandada por `SetCarBehind` como o ponto `carro − corda`), não o rumo do carro. Antes era a corda de 0,3 atrás → carrinho, que atrasava meia corda na entrada da curva: o carro virava e a câmera só depois. Zerar a corda não serve (comprimento zero cai no rumo do carro, com o balanço da derrapagem). Segue com lerp `ChaseTurnRate 12` (posição: `ChasePosRate 12`). Com 1,5 atrás e lerp 6 a corda e o atraso deixavam a câmera de lado do carrinho nas curvas; agora ela fica sempre atrás. Assim a câmera gira junto com a curva, sem balançar com a derrapagem. Só **fora do trilho** (`mode != OnSlot`, `offSlot[k]`) ela segura o rumo e só acompanha a posição. Antes usava o "rodando" da primeira pessoa (derrapagem ≥ `SpinIn 0,75`): numa curva no limite, o carrinho ainda no trilho fazia a curva e a câmera ficava reta e parava de olhar à frente, e parecia fugir do carro.
- **Zoom pela roda** (`userZoom`, 0,5× a 2×, passo 0,9): multiplica o `u` da Perseguição e o enquadramento da TV, por cima da distância das Opções. Cada câmera tem o seu, e só a do quadro onde está o mouse responde (tela dividida, `cam.pixelRect.Contains`). Fica salvo só enquanto o jogo está aberto.
- **Reinício:** trocar de modo ou de carrinho zera a direção (corte direto para a posição).

**Primeira pessoa** (`TopDownCamera.ApplyFirstPerson`, `SetCarTrack`, `InFirstPersonOf`):

- **Olho (câmera no capô):** `carro − frente × FpBack 0,08 + cima × FpUp 0,24` (era dentro da cabine, `+0,02` e `0,155`: só via a curva já dentro dela e girava com cada balanço). A direção `fpFwd` vem do **trilho**, não do rumo do carro: a corda atrás → carro virada `FpLookAhead 0,7` para o ponto `CamAhead` à frente, com lerp `FpTurnRate 8`; olha para `olho + fpFwd × 3 + cima × (½ subida até o ponto à frente − 0,25)`. Horizonte nivelado. Campo de visão de `FpFov0 68°` parado a `FpFovMax 80°` na velocidade máxima (lerp 1,5). Volta da Perseguição reinicia a direção (`fpReady`). A distância de *near* vai a 0,02 nesse modo e volta ao padrão nos outros.
- **Quando é "rodando":** a derrapagem (`CarState.slip`) passa de `SpinIn = 0,75`, ou o carrinho está fora do trilho (`mode != OnSlot`). `0,75` é a derrapagem em que a guinada chega a ~25° (`YawMax 38° × slip^1,4`, em `RaceSim`); o valor antigo, `0,3`, cortava com só ~9°, antes de o carrinho rodar de fato. Volta ao normal só com o carrinho no trilho e derrapagem abaixo de `SpinOut = 0,25`. A histerese evita piscar entre os dois modos.
- **Corte:** quando "rodando" começa ou termina, não há transição. Ao cortar para a traseira, a câmera vai direto para a posição atrás do carro (sem deslizar pela pista). Trocar de modo ou de carrinho faz o mesmo.
- **Cabine:** `CarView.SetCockpit` esconde o teto e a cabine do carrinho que a câmera ocupa, para não tapar a vista. Os outros carrinhos aparecem normalmente.
- **Menu:** a opção "Seguir" aparece também na primeira pessoa. A dica do modo é "Dentro do carrinho; quando ele roda, vira a traseira".
- Só a Unity tem esse modo; o HTML não foi alterado.

Código principal:

```csharp
// TopDownCamera.LateUpdate
if (RaceMode == RaceViewMode.FirstPerson && hasRaceTargets)
    { if (spun[k]) ApplyThirdPerson(); else ApplyFirstPerson(); return; }

// TopDownCamera.SetCarTrack (histerese)
if (!onSlot || slip >= SpinIn) spun[k] = true;
else if (slip < SpinOut)       spun[k] = false;
```

**Qual carrinho a câmera acompanha** (`RaceController.CamFocusCar()`, recalculado a cada quadro em `PlaceCars`):

- **Corrida online:** sempre o **seu** carrinho, `MyLane()`. O alvo escolhido no menu é ignorado ("No online, segue o seu carrinho").
- **Corrida livre com um humano só:** esse humano.
- **Senão:** `-1`; a TV segue o líder, a Perseguição e a Primeira pessoa seguem o alvo do menu.

**Perseguição e Primeira pessoa nunca seguem robô se há gente** (`RaceController.ChaseCar()`, fora do online, a cada quadro em `PlaceCars` e em `ApplyCameraSettings`): o alvo do menu (`cameraTarget`) vale se o trilho é de um humano presente (`sim.aiSkill[k] == 0 && sim.present[k]`); senão, o primeiro humano presente. Só robôs na pista: o alvo do menu. Antes, o alvo era usado direto, e no campeonato e na carreira o rodízio de trilhos punha a câmera num robô (o jogador no trilho 2 e o alvo no 1).

O slider **Distância** vale para a TV (zoom) e a Perseguição: `100%` é o padrão, a faixa é `40%–160%` (era 70%; seção 57).

Implementação: `RaceController.BuildCamMenu(root)` monta `.cam-menu`, `.cam-btn`, `.cam-pop` com um `.cam-opt` por modo (`CamModeValues`, `CamModes`, `CamModeHints`), o `.cam-sub` do alvo e o `SliderInt`. `RaceSettings` salva `cameraMode` (valor de `RaceViewMode`: 5, 2 ou 4; padrão 5), `cameraTarget` e `cameraDistance`.

Teste (Play mode, 2 robôs no oval com curvas, `sim.Step` avançado por `script eval` e `EditorApplication.Step()` para desenhar): compila sem erros; a TV escolhe o posto de canto e segue o líder (trocou do carrinho vermelho para o azul quando este assumiu a ponta); a Perseguição mostra o carrinho no terço de baixo e a curva seguinte à frente; o menu mostra os modos.

### 15.7.2 Tela dividida

Corrida offline (Corrida e Campeonato) com **2 a 4 humanos** (`sim.aiSkill[k] == 0` e presentes): uma câmera por jogador, cada uma no seu quadro (`Camera.rect`). Fica em `RaceController.Split.cs`. Liga e desliga no menu de câmera (**Tela dividida: sim/não**, `RaceSettings.splitScreen`, padrão sim). Não aparece no online. Com 1 humano ou com 5 e 6, a tela não se divide.

- **Quadros:** 2 humanos, um em cima e outro embaixo. 3 ou 4 humanos, grade 2×2. Com 3 humanos, o 4º quadro é a Transmissão de TV seguindo o líder. Os quadros começam depois do painel lateral (`PaneRect`: `splitX0 = SideWidth / largura da UI`, até 0,5); a faixa do painel fica com a `Câmera fundo` (preta, `cullingMask 0`, `depth` abaixo da principal), ligada só com `splitX0 > 0`.
- **Ordem fixa:** os humanos vão para os quadros pela `SplitKey`: no campeonato offline, o índice do piloto na bateria (`heat.p[k]`), para o rodízio trocar o trilho e não o quadro; na corrida livre, o trilho. Assim a câmera escolhida (`paneCam[i]`) fica com o mesmo jogador. `UpdateSplit` refaz o layout quando muda o número de quadros, o de humanos, o carro de algum quadro (`splitLaid`) ou a largura do painel lateral (`splitSide`).
- **Câmeras:** a principal é o quadro 0. As outras são cópias dela (`Instantiate`, sem `AudioListener`, sem a tag MainCamera), criadas uma vez e desligadas sem divisão. Todas recebem o estado dos carrinhos (`SetCarTrack`, `SetCarAhead`, `SetTrackFrame`) pelos laços `PaneCam(i)`/`CamCount` em `PlaceCars`.
- **Câmera de cada jogador:** cada quadro tem um botão no canto de cima à direita (`.pane-cam`, com a cor do trilho do jogador; nos quadros de cima, 54 px abaixo para não cobrir o menu geral). Clicar troca entre **Perseguição → Primeira pessoa → De cima** (`PaneModes`; a TV não entra, ela não é de um jogador só). A escolha fica em `RaceSettings.paneCam[4]` (valor de `RaceViewMode`, padrão 2), por quadro: o jogador do 1º quadro, o do 2º… Na tela dividida, o menu geral esconde os modos e o "Seguir" e fica só com a divisão e a distância. Cada quadro segue o seu carrinho (`SetThirdPersonCar`, `SetFollowCars` com só ele). Na divisão, só o `UpdateSplit` mexe no modo e no alvo das câmeras: o `PlaceCars` e o `ApplyCameraSettings` deixam a câmera principal em paz (antes, o `ChaseCar()` e o carro do quadro 0 se alternavam a cada frame e a câmera zerava a suavização, e o slider de distância cortava o quadro 0 a cada passo). A distância vai para todas as câmeras (`SetDistanceScale` em `PaneCam(i)`), e as cópias recebem o `Tilted` da principal.
- **Painéis:** `.pads--split` ocupa a tela toda com `pickingMode = Ignore` (sem isso, ela engolia os cliques do minimapa e do menu de câmera). O painel de cada jogador fica absoluto no canto de baixo à esquerda do quadro (`left` e `bottom` em %), com largura fixa `PadWidth2 520` / `PadWidth4 420` (esticado pelo quadro ficava desproporcional) e `margin-left 12` (o quadro já começa depois do painel lateral). Os painéis dos robôs somem (também em `DrawPadHeads`). Sem divisão, os estilos inline voltam a `null`.
- **Faixa livre por quadro** (`TopDownCamera.SetSafeArea`, para a De cima): embaixo, a altura do painel + 24 px; em cima, 60 px de placar nos quadros que tocam o topo da tela (senão 0,95); laterais de 0,04 a 0,96. Sem divisão, volta a `0,06–0,94 × 0,24–0,90`.
- **Cabine:** `RenderPipelineManager.beginCameraRendering` chama `SetCockpit` antes de cada câmera desenhar, então o teto some só no quadro de quem está dentro daquele carrinho.
- **Mouse:** na De cima, girar e dar zoom só valem na câmera do quadro sob o mouse (`cam.pixelRect.Contains`).
- **Relayout:** `LayoutForCars` chama `SplitDirty()`; `UpdateSplit` refaz os quadros quando muda o número de humanos ou de quadros, e desfaz a divisão fora da corrida.

- **Chuva:** com a divisão, a caixa da chuva cobre a pista inteira (`trackFrameRect` + 2 células × `k`) e a taxa sobe na proporção da área, até 6× (`RaceController.Wet.cs`), para chover em todos os quadros.
- **Etiquetas:** `TopDownCamera.Moved` dispara uma vez por câmera; `OnCamMoved` só chama `PlaceTags` na última (`CamCount` chamadas no frame).

Teste: compila. `PaneRect` por reflexão: com `splitX0 = 0`, os rects de antes; com 0,2, 2 quadros `(0,2; 0,5; 0,8; 0,5)` e `(0,2; 0; 0,8; 0,5)`, grade com colunas em 0,2 e 0,6 de largura 0,4. Ainda não foi visto rodando no Play.

### 15.8 Colisão entre os carrinhos

Os dois carrinhos correm em trilhos separados. Na reta e dentro do limite, eles **nunca** se tocam. A colisão aparece em dois casos, os mesmos do autorama de verdade:

1. **Raspão lado a lado:** numa curva, o carrinho de **dentro** derrapa, a traseira dele sai para fora e bate no carrinho do trilho de fora. O carrinho de fora, ao derrapar, joga a traseira para fora da pista e não alcança ninguém.
2. **Carrinho solto:** quem saiu da pista atravessa o outro trilho e acerta o carrinho que vem ali, ou os dois soltos batem entre si.

**O tamanho do carrinho é o que faz isso acontecer.** Os trilhos ficam a 0,5 célula um do outro. No autorama real o carrinho ocupa uns 3/4 desse espaço, e por isso ele tem **0,60 × 0,32 célula**. A traseira do carrinho de dentro alcança o vizinho com uns **20° de derrapagem**, o que dá cerca de 65% da barra. Com carrinhos finos (0,46 × 0,22), a traseira só chegava no outro trilho quando o carrinho já estava saindo: a colisão nunca acontecia.

#### Detecção: teste de eixos separados (SAT)

Cada carroceria é um retângulo girado (meio comprimento 0,30 e meia largura 0,16). Dois retângulos **não** se tocam se existe um eixo em que as sombras deles não se sobrepõem. Bastam 4 eixos: frente e lado de cada carrinho. O eixo de menor sobreposição dá a **normal** do choque (para onde empurrar) e a **profundidade**.

```csharp
public static class CarCollision
{
    public const float HalfLength = 0.30f, HalfWidth = 0.16f;

    // Devolve true se as carrocerias se sobrepõem. normal aponta de A para B.
    public static bool Overlap(Pose2 a, Pose2 b, out Vector2 normal, out float depth)
    {
        Vector2[] axes = { TrackMath.Dir(a.heading), TrackMath.Dir(a.heading + 90f),
                           TrackMath.Dir(b.heading), TrackMath.Dir(b.heading + 90f) };
        Vector2 d = b.pos - a.pos;
        normal = Vector2.zero; depth = float.MaxValue;
        foreach (var ax in axes)
        {
            float overlap = Radius(a, ax) + Radius(b, ax) - Mathf.Abs(Vector2.Dot(d, ax));
            if (overlap <= 0f) return false;                 // achou um eixo que separa
            if (overlap < depth) { depth = overlap; normal = Vector2.Dot(d, ax) < 0 ? -ax : ax; }
        }
        return true;
    }

    // Meia "sombra" do retângulo projetado no eixo.
    static float Radius(Pose2 p, Vector2 ax) =>
        HalfLength * Mathf.Abs(Vector2.Dot(TrackMath.Dir(p.heading), ax)) +
        HalfWidth  * Mathf.Abs(Vector2.Dot(TrackMath.Dir(p.heading + 90f), ax));
}
```

> Também dá para usar dois `BoxCollider` com `isTrigger` e `OnTriggerStay`. Mas os carrinhos se movem por código, sem física, e o SAT acima devolve a normal e a profundidade de que a resposta precisa.

#### Resposta

**Os dois no trilho (raspão).** O trilho prende os carrinhos de lado, então ninguém é empurrado para fora da fenda. A batida vira **derrapagem**:

| Momento | Efeito nos dois carrinhos |
|---|---|
| Primeiro contato | `slip += 0,15 + 0,03 × maior velocidade` |
| Enquanto encostam | `slip += profundidade × 8 × dt` e `v *= e^(−1,2 × dt)` (atrito) |

Quem estava derrapando já vinha com a barra alta e costuma sair. Quem foi atingido leva um susto: na simulação, o carrinho de fora chegou a 85–92% da barra sem sair. Se o jogador dele estiver no limite também, sai junto.

**Pelo menos um solto (batida de verdade).** É um choque entre massas iguais, com impulso na direção da normal:

```
vRel = (velB − velA) · normal          // < 0: estão se aproximando
J    = −(1 + 0,35) × vRel / 2          // 0,35 = quanto quica
velA −= J × normal ;  velB += J × normal
```

- **Carrinho solto:** recebe o impulso inteiro na velocidade e ganha giro (`± |J| × 60` graus por segundo). O sentido do giro vem do lado em que foi atingido: o produto vetorial entre "centro → ponto de contato" e o impulso.
- **Carrinho no trilho:** separe o impulso em duas partes. A parte **na direção da pista** muda a velocidade: atingido por trás, ele ganha velocidade; de frente, perde. A parte **de lado** vira derrapagem: `slip += 0,12 + 0,14 × |lateral|`. Se a barra encher, ele sai da pista, e o impulso da batida soma na velocidade de voo.
- **Separação:** afaste o carrinho solto pela profundidade, ao longo da normal, para eles não ficarem grudados. Se os dois estão soltos, cada um anda metade. O do trilho não se move de lado.
- **Carrinho voltando ao trilho** (estado `Returning`) não bate: está "na mão do fiscal".

```csharp
bool touching;

// Chame depois de mover os dois carrinhos, no mesmo frame (por exemplo, no RaceManager).
public void Collide(SlotCar a, SlotCar b, float dt)
{
    if (a.CurrentState == SlotCar.State.Returning || b.CurrentState == SlotCar.State.Returning) { touching = false; return; }
    if (!CarCollision.Overlap(a.Pose, b.Pose, out var n, out float depth)) { touching = false; return; }

    bool first = !touching;
    touching = true;
    if (first) { Sparks(Vector2.Lerp(a.Pose.pos, b.Pose.pos, 0.5f)); a.Hits++; b.Hits++; }

    if (a.CurrentState == SlotCar.State.OnSlot && b.CurrentState == SlotCar.State.OnSlot)
    {
        if (first) { float kick = 0.15f + 0.03f * Mathf.Max(a.Speed, b.Speed); a.AddSlip(kick); b.AddSlip(kick); }
        a.AddSlip(depth * 8f * dt); b.AddSlip(depth * 8f * dt);
        float drag = Mathf.Exp(-1.2f * dt); a.ScaleSpeed(drag); b.ScaleSpeed(drag);
    }
    else
    {
        float vRel = Vector2.Dot(b.WorldVelocity - a.WorldVelocity, n);
        if (vRel < 0)
        {
            float j = -(1f + 0.35f) * vRel / 2f;
            Vector2 half = (b.Pose.pos - a.Pose.pos) / 2f;
            a.ApplyImpulse(-j * n, half);
            b.ApplyImpulse(j * n, -half);
        }
        float share = a.CurrentState == SlotCar.State.Off && b.CurrentState == SlotCar.State.Off ? 0.5f : 1f;
        if (a.CurrentState == SlotCar.State.Off) a.Nudge(-n * depth * share);
        if (b.CurrentState == SlotCar.State.Off) b.Nudge(n * depth * share);
    }
    a.DeslotIfFull(); b.DeslotIfFull();
}
```

O `SlotCar` da seção 15.5 precisa expor:
- `Pose`: a pose atual da carroceria, a mesma que vai para o `transform`;
- `WorldVelocity`: no trilho, `direção(ângulo da pista) × Speed`; solto, `flyVel`;
- `AddSlip` e `ScaleSpeed`;
- `Nudge(Vector2)`, que soma em `flyPos`;
- `ApplyImpulse(impulso, r)`, com as regras acima;
- `DeslotIfFull()`, que chama `Deslot()` quando `Slip ≥ 1` e soma o último impulso em `flyVel`;
- o contador `Hits`.

#### Testes na simulação

| Cenário | Resultado |
|---|---|
| Os dois pilotando dentro do limite | Nenhum toque. A colisão não atrapalha quem pilota limpo. |
| T2 (dentro) derrapando 40% ou 65% ao lado de T1 | Nenhum toque. A traseira ainda não chega. |
| T2 derrapando 80% ao lado de T1 | 2 a 3 toques. T2 sai, e T1 vai a 80–92% da barra. |
| Os dois com o acelerador no fundo | 4 batidas de carrinho solto em 5 voltas. |

#### Interface

- **Faíscas** amarelas no ponto de contato por 0,35 s.
- **"Batida!"** no painel do jogador por 0,6 s.
- Coluna **Toques** no placar.
- Opção **Colisão entre carrinhos** nos ajustes, para desligar quando quiser só treinar.

---

## 16. Pontes, rampas e curvas inclinadas

O `index.html` já tem as duas coisas:
- **Ponte:** qualquer peça pode subir ou descer um nível de altura. Há também dois atalhos na paleta, as **Rampas** (teclas `U` e `D`).
- **Curvas inclinadas:** longa (90°) e curta (45°), nas teclas `7` a `0`.

O 8 deitado de 26 peças (`TrackSave.Eight`), feito com curvas curtas inclinadas, em que uma diagonal passa por cima da outra (seção 16.8), saiu do construtor: o botão **Exemplo: 8 com ponte** foi removido da Biblioteca. Ele continua como opção de pista na aba Corrida (`ex:oito`), com a mesma identidade (`81546106`).

Na Unity isso fica até mais simples que no HTML. A altura vira **Y de verdade**, e a câmera e o depth buffer resolvem quem aparece por cima.

### 16.1 Altura das peças

Cada peça ganha `rise`: `+1` sobe um nível, `-1` desce, `0` fica plana. A altura não é guardada por peça. Ela é calculada em sequência a partir da largada, igual à posição:

```
zEntrada(peça i) = zSaída(peça i − 1)          // a largada começa no chão (0)
zSaída(peça i)   = clamp(zEntrada + rise, 0, 2)
z(t)             = zEntrada + (zSaída − zEntrada) × t
```

Por que `rise` em vez de "altura da peça"? Porque inserir ou remover uma rampa no meio levanta ou abaixa **todo o resto** sozinho, como na pista de verdade.

No `TrackBuilder` (seção 6):

```csharp
[Serializable]
public class PieceInstance
{
    public PieceDefinition def;
    public int dir;
    public int rise;                         // -1 desce, 0 plana, +1 sobe
    public PieceInstance(PieceDefinition def, int dir, int rise = 0) { this.def = def; this.dir = dir; this.rise = rise; }
}

public struct Segment { public PieceInstance piece; public Pose2 a, b; public int zIn, zOut; }

public const int MaxLevel = 2;
public const float LevelHeight = 0.5f;       // 1 nível = meia célula de altura (vão para o carrinho passar)

// dentro de Rebuild(), no laço das peças:
int z = 0;
for (int i = 0; i < pieces.Count; i++)
{
    var p = pieces[i];
    var b = TrackMath.PoseAt(conn, p.def, p.dir, 1f);
    b.heading = TrackMath.Normalize(b.heading);
    int zOut = Mathf.Clamp(z + (i == 0 ? 0 : p.rise), 0, MaxLevel);
    segments.Add(new Segment { piece = p, a = conn, b = b, zIn = z, zOut = zOut });
    conn = b; z = zOut;
}
```

**Fechamento:** o circuito só fecha se a ponta chegar na largada **e** no chão:

```csharp
IsClosed = segments.Count > 1
    && Vector2.Distance(last.pos, origin.pos) < 0.02f
    && Mathf.Abs(Mathf.DeltaAngle(last.heading, origin.heading)) < 0.5f
    && segments[^1].zOut == 0;
```

Se fechar no plano mas não na altura, avise: "A ponta chega na largada, mas no nível 1. Desça até o chão."

### 16.2 Sobreposição com altura

Duas peças só se sobrepõem se estiverem perto no plano **e** na mesma altura. Guarde a altura de cada ponto amostrado em `FindOverlaps` (seção 6) e mude o teste:

```csharp
// pontos: (x, z da mesa) + altura em níveis
static bool Touches(List<Vector3> a, List<Vector3> b, float minSqr)
{
    foreach (var p in a) foreach (var q in b)
        if (Mathf.Abs(p.z - q.z) < 0.75f && (new Vector2(p.x, p.y) - new Vector2(q.x, q.y)).sqrMagnitude < minSqr)
            return true;
    return false;
}
```

Por que 0,75 nível de folga? O meio de uma rampa fica no nível 0,5 e não pode passar sobre nada nem sob nada. Só a parte plana da ponte (nível 1) passa sobre o chão (nível 0).

### 16.3 Malha com altura

No `AddStrip` (seção 5), a altura de cada vértice deixa de ser fixa:

```csharp
// y de um vértice: altura da peça naquele ponto + inclinação da curva
float VertexY(Segment s, float t, float lateral, float layerY)
{
    float y = (s.zIn + (s.zOut - s.zIn) * t) * TrackBuilder.LevelHeight + layerY;
    if (s.piece.def.banked)
    {
        // O lado de fora sobe. Na curva à direita (dir +1), o de fora é o esquerdo (lateral < 0).
        float bank = Mathf.Tan(s.piece.def.bankAngle * Mathf.Deg2Rad) * BankWeight(s, t);
        y += -s.piece.dir * lateral * bank;
    }
    return y;
}

// Transição de 20% em cada ponta, para não fazer degrau com a peça plana vizinha.
// Se a vizinha também for inclinada para o mesmo lado, mantenha 1 naquela ponta.
// (Versão atual: a vizinha plana também recebe a inclinação, em 0,6 célula; ver seção 16.5b.)
float BankWeight(Segment s, float t) => Mathf.Clamp01(Mathf.Min(t, 1f - t) / 0.2f);
```

Some ao `PieceDefinition` os campos `public bool banked;` e `public float bankAngle = 15f;`. Crie os assets **Curva longa inclinada** (90°) e **Curva curta inclinada** (45°), os dois com raio 2,5.

**Pilares:** a cada 1,25 célula ao longo de uma peça com `z(t) > 0,25`, ponha um cilindro fino do chão até a pista (`altura = z(t) × LevelHeight`). (Hoje é um pilar só por peça, no meio: seção 87.) Ponha também uma **mureta** dos dois lados das peças no alto: uma faixa vertical da malha, de `y` até `y + 0,08`.

**Carrinho na rampa:** a rotação passa a incluir a inclinação. Guarde a altura de cada ponto no `LanePath` e use a tangente 3D:

```csharp
Vector3 here = path.At3D(Distance), ahead = path.At3D(Distance + 0.1f);
transform.SetPositionAndRotation(here + Vector3.up * 0.05f, Quaternion.LookRotation(ahead - here) * Quaternion.Euler(0, -90f, 0));
// o "-90" é porque o modelo aponta para +X; LookRotation aponta o +Z para a frente
```

**Visual da altura:** com a câmera ortográfica de cima, a altura não aparece sozinha. Ligue sombras na Directional Light, levemente inclinada (rotação `(60, 30, 0)`, por exemplo). A sombra da ponte no chão é o que mostra que ela está no alto, como a sombra deslocada do HTML.

### 16.4 Corrida com ponte e rampa

| Situação | Regra |
|---|---|
| Rampa | `a −= slopeG × inclinação`, com `slopeG = 8` e `inclinação = (zSaída − zEntrada) / comprimento`. Subir freia e descer embala. Numa rampa de reta comprida, isso dá ±2 cél/s². |
| Sair da pista na ponte | O voo começa na altura em que estava e cai até o chão (no HTML, 3 níveis por segundo; na Unity, gravidade de verdade). |
| Colisão | Só se a diferença de altura for menor que 0,6 nível. Um carrinho passa embaixo do outro sem bater. |
| Recolocar | Volta para o trilho na altura da pista naquele ponto. |

No `LanePath`, guarde por ponto a altura, a inclinação e o multiplicador de aderência (seção 16.5), como já é feito com a curvatura.

### 16.5 Curva inclinada: por que dá para acelerar mais

Numa curva plana, só o atrito segura o carrinho de lado. Numa curva inclinada, o próprio piso empurra o carrinho para dentro da curva. A conta da física é:

```
aderência inclinada / aderência plana = (tan θ + μ) / (μ × (1 − μ × tan θ))
```

Com θ = 15° de inclinação e μ = 0,9, o multiplicador fica em **1,7**. No jogo isso vira só um número por peça (`BANK_GRIP = 1,7`), usado na conta da derrapagem:

```
excesso = v² × |curvatura| / (grip × multiplicador) − 1        // multiplicador = 1 na plana, 1,7 na inclinada
```

Como a velocidade limite é a raiz da aderência, a curva inclinada aceita √1,7 ≈ **1,30×** mais velocidade:

| Curva | Trilho de dentro | Trilho de fora |
|---|---|---|
| Plana | 8,1 cél/s (58% da máxima) | 8,9 (64%) |
| Inclinada | 10,5 (75%) | 11,6 (83%) |

Na simulação da pista com ponte, os carrinhos chegaram a **13,4 cél/s** nas inclinadas e a 10,6 nas planas.

Se o jogador abusar mesmo assim, ele derrapa e sai igual. A inclinada sobe o limite, não remove o limite.

### 16.5b Inclinação que continua na vizinha plana

Antes, a inclinação entrava e saía em 20% da própria curva, e a peça plana ao lado ficava reta. A torção acontecia num trecho curto e o muro de fora começava de repente na emenda. Agora:

- **Na curva inclinada**, a inclinação é inteira até a emenda, sem rampa, quando a vizinha é plana (`flatIn`/`flatOut`). O **loop não conta como vizinha plana** (ele não recebe a inclinação: o `SurfaceY` dele é a volta): contra um loop a inclinada faz a transição dentro dela, com `Cross` (1,5 célula), como contra uma inclinada oposta. Teste (largada, loop, curva longa inclinada, loop): borda de fora 0 na emenda, 0,045 em t = 0,1, 0,268 no meio e 0 de novo na outra emenda; antes começava em 0,268 (degrau).
- **Inclinada contra inclinada de sentido oposto:** a inclinação sobe de zero na emenda com uma suavização de **1,5 célula** (`CrossLength`, smoothstep), em vez dos 20% de antes, que formavam vinco. Os dois lados chegam a zero na emenda, então a pista passa pela altura plana no meio. Teste: a emenda fecha em 0,0000 nos três pontos do trilho, e o degrau máximo por passo no lado de fora é 0,026.
- **Comprimento:** a transição dura **1,5 célula** (`SpillLength`) nas retas e curvas no mesmo sentido, e **2 células** (`OppositeSpillLength`) na curva que vira para o lado oposto (S). Com 0,6, a superfície dobrava num vinco curto nas curvas longas, e a inclinada parecia encurtada. Na curva oposta, o lado de fora desce de 0,2679 a zero em 40 passos com degrau máximo de 0,020 por passo.
- **Na peça plana vizinha** (reta, curva, meia curva, cruzamento, e também rampa ou ponte, as peças no alto), a inclinação desce junto com `Spill`. Na rampa, a inclinação segue o mesmo caminho e o nível sobe por cima: `Ease(d) = 1 − p²(3 − 2p)`, com `p = d / 0,6` célula, `d` = distância até a emenda. Ela é 1 na emenda e 0 a 0,6 célula dentro, com inclinação zero nas duas pontas (sem quina).
- **Muro:** a peça plana ganha o muro da lateral de fora (só do lado da inclinada), com a altura multiplicada pelo mesmo `Spill`. Onde a altura é zero, o muro fica 0,003 abaixo da pista, escondido. Peça no alto já tem muro dos dois lados, então só acompanha a inclinação.
- **Carrinho:** o ângulo lateral (`LanePoint.bank`) vale para qualquer peça, não só para as inclinadas, então o carrinho deita também no trecho de transição. A aderência continua só nas inclinadas (`GripMultiplier`), então a física não muda.

```csharp
// TrackLayout (Core). Segment ganha: flatIn, flatOut (bool) e bankDirIn, bankDirOut (int, dir da inclinada vizinha).
public const float SpillLength = 1.5f;          // células: reta e curva no mesmo sentido
public const float OppositeSpillLength = 2f;    // células: curva que vira para o lado oposto (S)
public static float Spill(Segment s, float t, int dirSide)
{
    if (s.def.Banked) return 0f;          // qualquer peça plana, inclusive as no alto (rampa e ponte)
    float len = s.def.CenterLength;
    float LenIn = s.def.IsCurve && s.piece.dir == -dirSide ? OppositeSpillLength : SpillLength;
    LenIn = Mathf.Min(LenIn, s.bankDirIn == -s.bankDirOut ? len / 2f : len);   // acaba dentro da peça (16.5c)
    float wi = s.bankDirIn == dirSide ? Ease(t * len, LenIn) : 0f;
    float wo = s.bankDirOut == dirSide ? Ease((1f - t) * len, LenIn) : 0f;
    return Mathf.Max(wi, wo);
}
static float Ease(float dist, float length) { float p = Mathf.Clamp01(dist / length); return 1f - p * p * (3f - 2f * p); }

public static float SurfaceY(Segment s, float t, float lateral)
{
    float y = s.ZAt(t) * TrackMath.LevelHeight;
    float tan = Mathf.Tan(PieceCatalog.BankAngle * Mathf.Deg2Rad);
    if (!s.def.Banked)
    {
        float wp = Spill(s, t, 1), wm = Spill(s, t, -1);
        if (wp <= 0f && wm <= 0f) return y;
        int dir = wp >= wm ? 1 : -1;
        return y + (0.5f - dir * lateral) * tan * Mathf.Max(wp, wm);
    }
    float w = 1f;
    if (!s.bankIn && !s.flatIn) w = Mathf.Min(w, t / 0.2f);
    if (!s.bankOut && !s.flatOut) w = Mathf.Min(w, (1f - t) / 0.2f);
    return y + (0.5f - s.piece.dir * lateral) * tan * Mathf.Clamp01(w);
}
```

**Muro da vizinha plana** (`TrackPieceView.Build`): para cada lado com `bankDirIn`/`bankDirOut` igual ao sentido, o muro é uma faixa sobre toda a peça com a altura `wallH × Spill(s, t, dirSide) − 0,003`.

### 16.5c A malha segue a suavização (encaixes das pistas de 4 e de 6)

Dois defeitos apareciam nos encaixes, pequenos na pista de 2 e grandes na de 6 (tudo é 3× maior no mundo, e o carrinho não):

- **Reta com um passo só.** A malha da reta tinha 2 pontos (começo e fim), então a inclinação que vem da vizinha virava uma rampa reta de ponta a ponta, com vinco no encaixe, enquanto o carrinho seguia a curva suave de `SurfaceY`. Agora a peça plana vizinha de inclinada é fatiada, e o passo tem o mesmo tamanho no mundo nas três pistas:

```csharp
// TrackPieceView.Build
float stepK = TrackMath.Scale(faixas);
int n = d.IsCurve ? TrackMath.Steps(d, 4f / stepK)                    // 4° na pista de 2, 2° na de 4, 1,33° na de 6
    : s.bankDirIn != 0 || s.bankDirOut != 0 ? Mathf.CeilToInt(d.Length * stepK / 0.175f) : 1;
```

- **Transição maior que a peça.** Na reta curtinha (1 célula) a transição de 1,5 célula não cabia: sobrava 26% da inclinação na outra ponta, um degrau de 0,07 célula contra a vizinha plana. E numa reta entre duas inclinadas de sentidos opostos a altura pulava no ponto em que uma passava a outra. Agora a transição é limitada ao comprimento da peça, ou à metade dele quando as duas pontas têm inclinadas opostas (a pista passa plana no meio).

**Teste (`script eval`):** pista `largada, curva-longa-inclinada (+1), reta-curtinha, reta-curta, curva-curta-inclinada (−1), reta-curta, curva-curta-inclinada (+1), reta-comprida, meia-curva (−1)`. Degrau máximo nos encaixes (bordas e centro): **0,0000**. Maior distância entre a malha e a superfície em que o carrinho anda, no mundo:

| Pista | Antes | Depois |
|---|---|---|
| 2 trilhos | 0,1675 | 0,0047 |
| 4 trilhos | 0,3349 | 0,0028 |
| 6 trilhos | 0,5024 | 0,0019 |

### 16.5d Rampa arredondada

A rampa subia em linha reta, com quina onde encontrava a peça plana. Agora a superfície usa `Segment.ZSmooth(t)`: a rampa arredonda nas pontas que encontram peça plana (inclinação zero no encaixe) e segue reta na ponta em que a vizinha continua a mesma subida ou descida (`rampIn`/`rampOut`, marcados no `ComputeBanking`).

```csharp
// Segment. Hermite: inclinação a na entrada e b na saída (0 = arredonda, 1 = continua reta).
public float ZSmooth(float t)
{
    if (zIn == zOut) return zIn;
    float a = rampIn ? 1f : 0f, b = rampOut ? 1f : 0f, t2 = t * t, t3 = t2 * t;
    return zIn + (zOut - zIn) * ((t3 - 2f * t2 + t) * a + 3f * t2 - 2f * t3 + (t3 - t2) * b);
}
```

- **Quem usa `ZSmooth`:** `SurfaceY` (malha e altura do carrinho) e a altura dos pilares. A malha da rampa reta passa a ser fatiada como a vizinha de inclinada (16.5c).
- **Quem continua com `ZAt` (linha reta):** a sobreposição (`Analyze`), o nível do carrinho para colisão (`zs`) e o corte dos pilares em 0,25. As regras de montar pista não mudam.
- **Física não muda:** a rampa continua com a inclinação constante da peça em `SLOPE_G` (`gs`). Só o visual e a altura do carrinho mudam.
- **Vão da ponte:** a curva fica abaixo da linha reta na metade de baixo e acima na de cima, então onde a regra já deixava passar por cima ou por baixo, o vão real é igual ou maior.

**Teste (`script eval`):** pista `largada, reta-comprida (sobe), reta-curta, reta-comprida (sobe), reta-comprida (desce), curva-longa (desce), reta-curta`. Degrau nos encaixes: **0,0000**. Maior quebra de inclinação num encaixe: de **0,500** para **0,005** nível por célula (o resto é a diferença de comprimento entre a reta e a curva que descem juntas). Inclinação máxima da superfície: 0,375 nível por célula (em linha reta era 0,250). Maior distância para a linha reta: 0,148 nível.

**Teste de 16.5b (sem Play mode, `script eval`):** pista `largada, reta-comprida, curva-longa-inclinada (dir +1), reta-comprida, reta-curta`. Na emenda, a altura do lado de fora é **0,2679** dos dois lados (curva no fim e reta no início, iguais). Na reta, o lado de fora vai a 0,0695 em t = 0,1 (0,4 célula) e a 0 em t = 0,2 (0,8 célula, já fora dos 0,6).

**Varredura de emendas:** inclinada (dir ±1) junto de cada peça plana (largada, curva longa, meia curva, reta comprida, curta e curtinha, cruzamento, cruzamento curto), com a plana antes ou depois, em nível 0 e em rampa (nível 0 → 1), com dir ±1. Todas batem: salto 0 na emenda e o mesmo valor do lado de fora dos dois lados. Na rampa, a emenda fica em 1,0179 (0,75 do nível + 0,2679 da inclinação). Antes desta correção, a rampa e as peças no alto ficavam de fora do espalhamento: a inclinada tinha 20% de transição contra a rampa. Não foi feito teste visual de Play mode.

### 16.6 Testes feitos (pista "Exemplo: 8 com ponte")

| Teste | Resultado |
|---|---|
| Pista fecha, sem sobreposição | Sim. A ponte (peça 11, nível 1) passa exatamente sobre a peça 24 (chão). |
| Mesma pista com as rampas planas | Acusa sobreposição nas peças 10, 11, 12, 23, 24 e 25. |
| Só subir, sem descer | "Fecha no plano" mas não no nível: aviso de nível 1. |
| Carrinho na ponte em cima do outro | Camadas 1 e 0, nenhum toque. |
| 1/10 s com acelerador cheio a 8 cél/s | Plano 9,82 · subindo 9,64 · descendo 9,99. |
| Corrida de 5 voltas, os dois a 115% do limite | Os dois trilhos chegam juntos (27,2 s). No 8, cada carrinho faz um lóbulo por dentro e o outro por fora, então os trilhos têm o mesmo comprimento. |
| Acelerador sempre no fundo | 11 a 13 saídas em 5 voltas. |

### 16.7 Texturas novas

| Arquivo | Uso |
|---|---|
| `pista-curva-inclinada-direita.png`, `pista-curva-inclinada-esquerda.png` | Faixa inteira da curva inclinada: listras amarelas transversais, clareia rumo ao lado de fora e tem muro no lugar da zebra |
| `icone-curva-longa-inclinada-*.png`, `icone-curva-curta-inclinada-*.png` | Ícones da paleta |
| `icone-rampa-sobe.png`, `icone-rampa-desce.png` | Ícones das rampas, com setas amarelas apontando para o lado alto |
| `icone-reta-curtinha.png` | Ícone da reta de 1 célula |

No save (seção 9), cada peça ganha o campo opcional `"altura": "sobe"` ou `"desce"`, e os tipos novos são `reta-curtinha`, `curva-longa-inclinada` e `curva-curta-inclinada`. É o mesmo formato do HTML.

### 16.8 O 8 com ponte, peça por peça

O 8 deitado é o traçado clássico de autorama com ponte. Cada lóbulo vira 270° e as duas diagonais se cruzam em ângulo reto no meio. Todas as curvas são **curtas inclinadas** (45°), seis por lóbulo.

| Trecho | Peças | Rumo |
|---|---|---|
| Largada | Base de largada | leste |
| Lóbulo direito | curta dir., reta curta, curta dir., curta dir., reta curta, curta dir., reta curta, curta dir. | de 0° até 225° |
| Diagonal de cima | reta comprida **sobe**, reta curtinha (**a ponte**), reta comprida **desce** | 225° |
| Lóbulo esquerdo | curta esq., reta curta, curta esq., reta curta, curta esq., curta esq., reta curta, curta esq., reta curta, curta esq. | de 225° até −45° |
| Diagonal do chão | reta comprida, reta curtinha (passa embaixo da ponte), reta comprida | −45° |
| Fechamento | curta dir. | de −45° até 0° |

Ocupa 22,7 × 8,8 células. O meio da ponte cai exatamente sobre o meio da reta curtinha do chão.

**Por que precisa da reta curtinha.** Com curvas de raio 2,5, a distância entre os dois lóbulos ao longo de cada diagonal sai sempre **5 + um número par** de células. É uma conta de geometria, não de ajuste. As retas de 2 e 4 só somam números pares, então o 8 nunca fecha só com elas. Por isso o autorama de verdade vende retas de 1/4. Aqui, cada diagonal tem 4 + 1 + 4 = 9 células.

As retas curtas dentro dos lóbulos, duas delas na diagonal, servem para empurrar os lóbulos para longe do centro. Elas deixam 4 células de cada lado da ponte para as rampas.


## 17. Fechar o circuito sozinho (tecla Q)

Já está no projeto: `Core/TrackCloser.cs`, chamado pelo botão **Fechar circuito** do painel e pela tecla **Q**. O HTML usa o mesmo algoritmo.

- **Conta exata.** As curvas de 45° geram coordenadas com √2. Cada coordenada é guardada como `(a + b·√2) / 8`, com `a` e `b` inteiros (struct `Q`), então "chegou na largada" é uma comparação exata, sem tolerância.
- **Busca agressiva dos dois lados.** Expande até 15 peças a partir da ponta da pista e até 15 a partir da largada, andando de ré. De ré, cada curva vira para o lado oposto (`MIRROR`). As duas buscas se encontram num mesmo estado (posição + rumo), e o fechamento tem no máximo 30 peças.
- **Árvore enxuta e podas** (`ExpandAt`, classes `Tree` e `Obstacles`):
  - Cada nó guarda só estado, pai e peça; a sequência é refeita subindo pelos pais (`Tree.Seq`). Os até 8 nós de um mesmo estado formam uma lista ligada (`head`, `next`). Só o primeiro caminho até um estado é expandido; os outros ficam como variantes para a junção.
  - **Distância:** descarta o estado a mais de `4 · profundidade` células da raiz do outro lado (nenhuma peça avança mais de 4).
  - **Pista:** descarta a peça que passa a menos de 0,8 célula de um ponto da pista no chão (o teste final usa 0,92, então só sai o que com certeza sobrepõe). Os pontos ficam numa grade de 1 célula; cada peça tem os seus pontos a cada ~0,5 célula pré-calculados por rumo (`sampleTab`). Ficam de fora a peça da ponta e a que encosta no destino, os trechos no alto (ponte, rampa, volta do loop) e o vão do salto. Com a ponta no alto não há essa poda, porque as retas que descem podem cair em qualquer peça.
  - **Feixe:** cada camada segue com no máximo `Beam = 20000` estados, os mais perto da raiz do outro lado. Sem isso, com √2 nas coordenadas quase todo caminho cai num estado novo e a profundidade 12 nunca terminava.
- **Critério melhorado.** Para cada estado, guarda até 8 sequências. Ordena os candidatos por: (1) número de peças, (2) menos curvas completas (muito importante para velocidade), (3) comprimento total (mais elegante), (4) menos meias-curvas, (5) mais retas. Testa até 3000 contra sobreposição e recusa o que passa por cima da pista.
- **Busca progressiva (sem travamento).** Para evitar travar a Unity em pistas complexas, a busca tenta profundidades crescentes:
  - Profundidade 6: até 200 verificações (< 50ms, pistas simples)
  - Profundidade 9: até 600 verificações (pistas normais)
  - Profundidade 12: até 1500 verificações (pistas complexas)
  - Profundidade 15: até 3000 verificações (pistas muito complexas)
  
  Se uma profundidade mais baixa encontrar solução, retorna imediatamente. Isso mantém o editor responsivo para casos comuns e garante que pistas complexas também sejam resolvidas.

- **Altura e estilo.** Se a ponta está no alto, encaixa rampas que descem: primeiro na reta comprida, depois na curta, depois em qualquer reta. Se a pista usa mais curvas inclinadas que planas, o fechamento também usa inclinadas.
- **Desfazer.** O fechamento entra como uma ação só: Ctrl+Z tira tudo.
- **Loop e rampa de salto na pista.** A busca só coloca retas e curvas, mas precisa percorrer a pista que já existe para saber onde está a ponta (e, de ré, o destino atrás da largada). O loop avança 2 células e sai 1 para o lado (`LoopShift`): tem dois movimentos próprios na tabela (`Moves[7]` direita, `Moves[8]` esquerda), fora da busca (`SearchMoves = 7`). De ré ele não espelha: desliza para o mesmo lado, como no `TrackMath.EntryFor`. A rampa de salto e o cruzamento são retas na planta (4 e 2 células). Antes disso o loop contava como reta curta, a ponta saía 1 célula errada e a pista com loop nunca fechava.

- **Cancelável, com indicador.** A busca não roda de uma vez: ela anda aos poucos e dá para parar a qualquer hora. Em pistas sem fechamento curto, a busca de profundidade 12/15 é pesada (nos testes, 3,4 GB de memória e 37 s no Node para uma ponta longe da largada), e rodar de uma vez travava a máquina.
  - **Fatias de ~8–10 ms por quadro.** O trabalho vira um iterador (`IEnumerator` na Unity, função geradora `function*` no HTML) que dá `yield` a cada 32 estados expandidos, a cada 64 estados juntados e a cada candidato testado. Quem chama dá `Pump(ms)`/`pump(ms)`; a tela continua respondendo entre as fatias.
  - **Indicador.** Enquanto roda, o botão **Fechar circuito** dá lugar a um quadro com o texto (`Procurando com até 18 peças… testando 230 de 600`), os segundos decorridos, uma barra de progresso e o botão **Cancelar (Esc)**. No HTML o quadro flutua no canto da mesa, no lugar do aviso.
  - **Barra.** Cada profundidade tem um peso (`1, 2, 4, 8`, porque o custo cresce rápido). Dentro dela: 0–20% expandir a frente, 20–40% expandir a ré, 40–50% juntar, 50–100% testar candidatos.
  - **Cancelar.** Botão, tecla **Esc**, ou qualquer edição da pista (colocar/remover peça, desfazer, refazer, arrastar a largada, trocar de aba): a busca para na hora, nada entra na pista e aparece "Busca cancelada." Quando termina sozinha, as peças entram como uma ação só.
  - **Candidatos por grupo.** Em vez de ordenar todos os candidatos de uma vez, eles ficam em grupos por número de peças (com os critérios já calculados) e só se ordena o grupo da vez. A ordem final é a mesma; quase nunca os grupos maiores são tocados.
  - **Passou por cima da pista.** Se um fechamento curto só fecha passando por cima da pista, a busca continua em profundidades maiores (HTML e Unity iguais) e só avisa "Todo fechamento curto passa por cima da pista" se nenhuma achar.

**Implementação (C#):**
- `TrackCloser.Start(origin, frente, tras, preferBanked)`: devolve um `TrackCloser.Job` sem rodar nada. O `Job` tem `Pump(ms)`, `Cancel()`, `Done`, `Cancelled`, `Result`, `Progress` (0..1), `Status` e `Elapsed`.
- `TrackCloser.Close(...)`: a versão de uma vez só (`Start` + `Pump(long.MaxValue)`), para testes e scripts.
- `CloseAtDepth()`: iterador da busca bidirecional com profundidade e limite de verificações de uma etapa.
- `ExpandAt()`: iterador que expande até `maxDepth` peças a partir de um estado e enche o mapa (estado → lista de sequências).
- `TrackBuilder`: `BeginAutoClose()` (devolve a mensagem se não há o que buscar), `PumpAutoClose(ms)` (a cada quadro; quando acaba, entra na pista com `Commit` e avisa), `CancelAutoClose()`, `CloseJob`/`Closing`, e `AutoClose()` de uma vez só. `Commit`, `Undo`, `Redo`, `BeginEdit` e `ShowTrack` cancelam a busca.
- `BuilderPanel`: `PumpClose()` no `Update` (8 ms por quadro), `closeBox` com `meter`/`meter-fill` (classes `.close-box` no USS) e botão Cancelar; Esc cancela; trocar para Corrida/Campeonato cancela.

**Implementação (HTML):** `Closer.start(origin, frente, banked, tras)` devolve o job (`pump`, `cancel`, `done`, `result`, `progress`, `status`, `elapsed`); `Closer.close(...)` roda de uma vez. `autoClose()` bombeia o job com `setTimeout` em fatias de 10 ms e mostra `#closing`; `cancelClose()` é chamado por `commit`, `undo`, `redo`, `setMode`, pelo botão e por Esc.

**Constantes progressivas** (em `TrackCloser.cs`):
```csharp
static readonly int[] ProgressiveDepths = { 6, 9, 12, 15 };
static readonly int[] ProgressiveChecks = { 200, 600, 1500, 3000 };
static readonly float[] StageWeights = { 1f, 2f, 4f, 8f };   // peso de cada etapa na barra
```

**Testes feitos:**
- HTML (`ferramentas/teste-html.js`): mesmas respostas de antes nas 4 pistas de teste (5, 12, 9 e 17 peças). Com `performance.now` real, `pump(10)` nunca passou de ~50 ms por fatia na pista de 17 peças (31 s no total); `cancel()` para na hora. `autoClose` → `cancelClose` deixa a pista intacta; concluir fecha (5 → 10 peças) e Ctrl+Z volta; editar durante a busca cancela.
- Unity (`script eval`): a pista de 12 peças dá a mesma resposta do HTML (curva longa · direita, meia curva · direita, reta comprida, reta curtinha, …). Na pista pesada, `Pump(10)` + `Cancel()` funcionam, mas o coletor de lixo do Mono faz algumas fatias passarem de 500 ms quando a busca fica grande: é a hora de cancelar.

- Árvore enxuta, podas e feixe (`script eval`, `Start` + `Pump(50)` com limite de 20 s por caso; origem (10, 10) rumo 0). A versão anterior, nos 4 casos difíceis abaixo, passou de 10 minutos e de 43 GB de memória no Editor sem terminar. A nova: os 8 casos de loop/salto/rampa dão as mesmas peças, em 28–118 ms; U que fecha por dentro, 3 peças em 69 ms; ponta longe (5 retas compridas, meia curva, 2 retas), 13 peças em 760 ms (5,5 s sem o feixe); 8 aberto, 8 peças em 69 ms; espiral com a ponta presa dentro da pista, "Todo fechamento curto passa por cima da pista" em 7,6 s (sem o feixe, não terminava).
- Loop, salto e rampas (`script eval`, `TrackCloser.Close` + `TrackLayout.Analyze`; todos `closed`, 0 sobreposições, 70–140 ms): loop à direita na reta (5 peças: o retorno ganha uma reta curtinha entre as curvas, 6 células de largura); loop à esquerda (7 peças); loop atrás da largada (5); loop na diagonal, entre meias curvas (9); salto na frente (3) e atrás da largada (5); ponta 2 níveis no alto (5, com duas retas compridas que descem); loop + ponta 1 nível no alto (5, uma reta que desce).

## 18. Cruzamento (X)

Duas peças, já no catálogo (`PieceCatalog.Cross` e `CrossS`):

| Peça | id no JSON | Tecla | Comprimento | S de cada trilho |
|---|---|---|---|---|
| Cruzamento | `cruzamento` | X | 4 células | 4,038 |
| Cruzamento curto | `cruzamento-curto` | B | 2 células | 2,075 |

- **Caminho do trilho.** Na peça, o trilho sai de um lado e chega no outro: deslocamento `offset · cos(π·t)` (`PieceDef.LaneOffsetAt`). O comprimento do S é igual para os dois trilhos (`CrossLaneLength`).
- **Troca de lado.** Depois de cada cruzamento, o sinal do deslocamento inverte. O `LanePath` do `RaceSim` faz isso ao montar o caminho.
- **Número ímpar de cruzamentos.** O carrinho só volta ao trilho de partida depois de 2 voltas. O caminho então cobre 2 voltas e tem 2 bandeiradas (`marks`). A volta é contada por `LineCount(d) − 1`. No resumo, os dois trilhos aparecem com a média: o mesmo comprimento.
- **Textura.** `pista-cruzamento.png` (256×1024) e `pista-cruzamento-curto.png` (256×512) cobrem a peça inteira (`vScale = 1 / Length`), com as fendas em X e a faixa amarela no meio. Materiais `theme.cross` e `theme.crossShort`.

## 19. Campeonato

Terceira aba, ao lado de Construtor e Corrida. No HTML ela já funciona; a seguir, como fazer igual na Unity.

### 19.1 Como funciona

- **Campeonato** = nome + pilotos (2 a 8) + etapas. **Etapa** = uma pista com um número de voltas.
- **Bateria** = uma largada com 2 carros. Cada etapa tem **N baterias** (N = número de pilotos), em **rodízio em ciclo**: na bateria k correm o piloto k no trilho 1 e o piloto k+1 no trilho 2.

| Pilotos | Baterias da etapa |
|---|---|
| 2 | A×B, B×A (a troca de lado) |
| 3 | A×B, B×C, C×A |
| 4 | A×B, B×C, C×D, D×A |

  Cada piloto corre **exatamente uma vez em cada trilho**, nunca fica sem par e não precisa de todos contra todos.
- **Resultado da etapa:** mais voltas primeiro, depois o **tempo somado** das duas baterias. É o que permite comparar pilotos que não correram juntos.
- **Fim da bateria:** quando os dois chegam, ou **30 s** depois da bandeirada do primeiro. Quem não terminou fica com as voltas que fez, e o tempo dele é o tempo da prova nesse momento.
- **Pontos:** 10 · 8 · 6 · 5 · 4 · 3 · 2 · 1 por posição, **+1 para a melhor volta da etapa**. Desempate da tabela geral: vitórias, pódios, tempo total.
- **Regras fixas:** ao começar, o campeonato copia a velocidade, a rampa do acelerador, a aderência e a colisão dos ajustes da corrida. Assim, todas as baterias correm com as mesmas regras.
- **Cópia das pistas:** o campeonato guarda uma cópia de cada pista. Editar a pista na biblioteca no meio do caminho não muda o campeonato.
- **Salvar a bateria:** depois da bandeirada, a bateria só conta quando alguém aperta **Salvar e seguir** (Enter). **Correr de novo** descarta a bateria e larga outra vez. O campeonato fica salvo depois de cada bateria, e dá para fechar e continuar outro dia.

### 19.2 Dados

`Scripts/Champ/ChampData.cs`. Os nomes dos campos são os mesmos do HTML (`localStorage`: `autorama-pilotos-v1`, `autorama-campeonatos-v1`, `autorama-recordes-v1`).

```csharp
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Autorama
{
    [Serializable] public class Pilot
    {
        public string id, name, tag; public string color;    // color: "#RRGGBB"
        public bool ai; public int skill = 50;               // piloto IA e qualidade 1–100 (seção 19.10)
    }

    [Serializable] public class Stage { public string name; public int laps = 5; public string hash; public TrackSave data; }

    [Serializable] public class HeatResult
    {
        public int laps; public float time; public bool dnf;
        public float best = -1;                  // -1: nenhuma volta completa
        public int offs, hits;
        public bool rec, raceRec, pb;            // bateu recorde de volta, de corrida, ou o melhor pessoal
    }

    [Serializable] public class Heat
    {
        public int s;                            // etapa
        public int[] p = new int[2];             // índice dos pilotos: [trilho 1, trilho 2]
        public HeatResult[] res;                 // null até salvar
        public bool Saved => res != null && res.Length == 2;
    }

    [Serializable] public class ChampRules { public float vmax, ramp, grip; public bool collide; }

    [Serializable] public class Championship
    {
        public string id, name; public long created, finished;
        public ChampRules rules;
        public List<Pilot> pilots = new List<Pilot>();
        public List<Stage> stages = new List<Stage>();
        public List<Heat> heats = new List<Heat>();
    }

    public static class ChampRulesTable
    {
        public static readonly int[] Points = { 10, 8, 6, 5, 4, 3, 2, 1 };
        public const float Cutoff = 30f;
        public const int MaxPilots = 8;
        public static readonly string[] Colors = { "#E0362C", "#2563EB", "#F2B705", "#16A34A", "#9333EA", "#F97316", "#0EA5B7", "#E04B95" };
    }
}
```

Os 8 nomes das cores, na ordem: Vermelho, Azul, Amarelo, Verde, Roxo, Laranja, Ciano, Rosa. Dois pilotos do mesmo campeonato não podem ter a mesma cor.

A **sigla** são as 3 primeiras letras do nome, sem acento e em maiúsculas (André → AND). O jogador pode trocar.

### 19.3 Rodízio

```csharp
public static List<Heat> MakeHeats(int nPilots, int nStages)
{
    var list = new List<Heat>();
    for (int s = 0; s < nStages; s++)
        for (int k = 0; k < nPilots; k++)
            list.Add(new Heat { s = s, p = new[] { k, (k + 1) % nPilots } });
    return list;
}

// A bateria da vez: a primeira sem resultado. -1 = campeonato encerrado.
public static int CurrentHeat(Championship c) => c.heats.FindIndex(h => !h.Saved);
```

**Teclas com um humano só** (Unity, `RaceController.KeySet`): o rodízio põe o mesmo piloto ora no trilho 1, ora no 2. Quando só um dos carrinhos da bateria é humano (o outro é IA), ele usa sempre **A · S**, em qualquer trilho; o controle na tela, o texto da bateria ("acelera A · recoloca S") e a leitura do teclado seguem essa regra. Com dois humanos continua A · S no trilho 1 e L · K no 2. Na corrida livre contra o robô nada muda (o humano já é o trilho 1); no online já era sempre A · S.

```csharp
int KeySet(int k)
{
    bool h0 = sim.aiSkill[0] <= 0, h1 = sim.aiSkill[1] <= 0;
    return h0 != h1 ? 0 : k;          // 0 = A·S, 1 = L·K
}
```

Teste (`script eval`): IA (0, 0) → trilho 1 A, trilho 2 L; IA (0, 70) → A, A; IA (70, 0) → A, A; IA (70, 70) → A, L (com dois robôs as teclas não são lidas).

### 19.4 Mudanças no RaceSim

**1. Regras e voltas.** Para cada bateria, o `RaceController` cria o `RaceSim` com um `RaceSettings` montado a partir de `champ.rules` e de `stage.laps`. Os ajustes salvos da aba Corrida não mudam.

**2. Tempo limite.** Um campo novo e uma linha no `Step`:

```csharp
public float? cutoff;          // null na corrida livre; 30 no campeonato
public float? bestT;           // melhor volta da bateria até agora

// no Step, logo depois de avançar t:
if (phase == Phase.Running && cutoff.HasValue && winner >= 0 && t - cars[winner].finish.Value >= cutoff.Value)
    phase = Phase.Done;
```

**3. Aviso de volta.** Um evento `LapDone(int car, float lap)`, disparado antes de atualizar `best` e `bestT`. É ele que mostra o recorde na hora (19.6).

### 19.5 Resultado da etapa e tabela geral

```csharp
public class StageRow { public int i, laps, runs, offs, hits, pts = -1; public float time, best = -1; public bool fast; }

public static (List<StageRow> rows, bool complete) StageResults(Championship c, int s)
{
    var rows = new List<StageRow>();
    for (int i = 0; i < c.pilots.Count; i++) rows.Add(new StageRow { i = i });
    bool complete = true;
    foreach (var h in c.heats)
    {
        if (h.s != s) continue;
        if (!h.Saved) { complete = false; continue; }
        for (int k = 0; k < 2; k++)
        {
            var r = h.res[k]; var row = rows[h.p[k]];
            row.laps += r.laps; row.time += r.time; row.runs++; row.offs += r.offs; row.hits += r.hits;
            if (r.best >= 0 && (row.best < 0 || r.best < row.best)) row.best = r.best;
        }
    }
    rows.RemoveAll(r => r.runs == 0);
    rows.Sort((a, b) => a.laps != b.laps ? b.laps.CompareTo(a.laps) : a.time.CompareTo(b.time));
    if (complete)
    {
        for (int pos = 0; pos < rows.Count; pos++) rows[pos].pts = pos < ChampRulesTable.Points.Length ? ChampRulesTable.Points[pos] : 0;
        StageRow fastest = null;
        foreach (var r in rows) if (r.best >= 0 && (fastest == null || r.best < fastest.best)) fastest = r;
        if (fastest != null) { fastest.fast = true; fastest.pts++; }
    }
    return (rows, complete);
}
```

A tabela geral soma só as etapas completas: pontos, vitórias (1º na etapa), pódios (até 3º), melhores voltas e tempo. A ordem é pontos, depois vitórias, depois pódios, depois menor tempo.

A setinha ▲▼ compara a posição atual com a tabela calculada sem a última etapa completa.

### 19.6 Recordes

**Identidade da pista.** O recorde fica preso à **forma da pista**, não ao nome nem à posição na mesa:
- a mesma pista salva com outro nome mantém o recorde;
- mudar uma peça faz dela outra pista.

A identidade é o FNV-1a de 32 bits do texto `largada:0:0|reta-comprida:0:0|meia-curva:-1:0|…`, com a peça escrita como `id:sentido:altura`:
- o id é o mesmo do JSON;
- o sentido é −1 para a esquerda, 1 para a direita e 0 nas retas;
- a altura é 1 para sobe, −1 para desce e 0 para plana.

O HTML calcula exatamente o mesmo número.

```csharp
public static string TrackHash(TrackSave t)
{
    var sb = new System.Text.StringBuilder("largada:0:0");
    foreach (var p in t.pecas)
    {
        int dir = p.sentido == "esquerda" ? -1 : p.sentido == "direita" ? 1 : 0;
        int rise = p.altura == "sobe" ? 1 : p.altura == "desce" ? -1 : 0;
        sb.Append('|').Append(p.tipo).Append(':').Append(dir).Append(':').Append(rise);
    }
    uint h = 0x811c9dc5;
    foreach (char ch in sb.ToString()) { h ^= ch; h *= 0x01000193; }
    return h.ToString("x8");
}
```

**O que fica guardado por pista:**
- **Volta:** o recorde absoluto, com tempo, piloto (cópia com nome, sigla e cor), data e campeonato.
- **Por trilho:** um recorde para cada trilho. Fica de fora quando a pista tem número **ímpar** de cruzamentos, porque aí cada carrinho passa pelos dois trilhos.
- **Corrida:** um recorde por número de voltas. 5 voltas só se compara com 5 voltas.
- **Pessoal:** a melhor volta e a melhor corrida de cada piloto.

**Quando gravar.** Só ao **Salvar e seguir** a bateria. Antes disso, cada volta completa só compara (evento `LapDone`):
- se a volta for menor que o recorde salvo e que a melhor volta da bateria, o controle mostra "**Recorde da pista!**" em amarelo por 2,5 s;
- se for só menor que o melhor pessoal (que já existia), mostra "**Melhor volta pessoal!**" em verde.

**Corrida livre.** Não grava recorde. Na Unity, os recordes da pista aparecem no cartão antes da largada (seção 39), se ela tiver algum.

**Online e cartão antes da largada:** seção 39.

### 19.7 Telas (UI Toolkit)

**Montar o campeonato:**
- Nome do campeonato.
- **Pilotos:** cadastro com marcar e desmarcar. A ordem em que marca é a ordem do rodízio. Cada piloto tem Editar e Apagar, e um piloto com cor repetida mostra o aviso "cor repetida".
- **Formulário de piloto:** nome, sigla e as 8 bolinhas de cor. As cores já usadas aparecem apagadas.
- **Etapas:** miniatura, voltas com − e +, botões para subir, descer e tirar.
- **Pistas disponíveis:** da construção, os exemplos e a biblioteca, cada uma com o recorde.
- **Regras e plano:** "3 pilotos · 2 etapas · 6 baterias · cerca de 2 min". A estimativa é, por bateria, voltas × comprimento ÷ (60% da velocidade máxima) + 10 s.
- **Começar:** fica desligado com o motivo à vista (menos de 2 pilotos, cor repetida, nenhuma etapa).
- **Campeonatos anteriores:** cada um abre a tabela final e tem "Apagar do histórico".

**Durante o campeonato:**
- **Ficha da bateria:** a etapa e as voltas, os dois pilotos com a cor deles, "Trilho 1 · fora" e "Trilho 2 · dentro" (o trilho mais curto é o de dentro; se forem iguais, não diz) e as teclas de cada um.
- **Botões:** Largar (Enter); Recomeçar bateria durante a prova; depois da bandeirada, Salvar e seguir (Enter) e Correr de novo.
- **Placar:** voltas, última, melhor, saídas e toques. O carrinho e a borda do controle ganham a **cor do piloto** (no HTML, a variável CSS `--car` e `--lane`).
- **Resultado da etapa:** a etapa da última bateria salva. Enquanto não termina, tem a coluna Bat. (1/2, 2/2) e os pontos ficam "—".
- **Tabela geral** com a setinha ▲▼.
- **Recordes** da pista em uso e o melhor de cada piloto nela.
- **Lista das etapas:** ✓ e o vencedor, ou quantas baterias faltam.
- **Faixa no meio da mesa:** quem venceu a bateria, com "RECORDE" e de quem, se houve. Na primeira bateria de uma etapa nova, quem venceu a anterior.

**No fim:**
- Pódio (2º, 1º, 3º).
- Prêmios:
  - mão mais rápida (melhor volta do campeonato);
  - rei do muro (mais saídas de pista);
  - para-choque (mais toques);
  - número de recordes batidos.
- Botão **Arquivar e montar outro**, que guarda a tabela final no histórico.

### 19.8 Onde salvar

Pasta `Application.persistentDataPath/autorama/`:
- `pilotos.json`
- `campeonatos.json`, com o rascunho, o campeonato ativo e o histórico
- `recordes.json`

O `JsonUtility` não lê dicionário. Os recordes no HTML são um mapa `{ hash: { lap, lanes, race: { voltas: … }, pb: { piloto: … } } }`. Para ter **o mesmo JSON** nos dois, use o pacote `com.unity.nuget.newtonsoft-json`. Se preferir o `JsonUtility`, troque os mapas por listas (`List<TrackRecords>` com o campo `hash`).

### 19.9 Testes feitos (HTML, simulação com pilotos-robô)

3 pilotos e 2 etapas: Oval com 3 voltas e 8 com ponte com 2 voltas. Os robôs aceleram até um limite diferente cada um: 105%, 112% e 122% do que a curva aguenta.

| Bateria | Pista | Trilho 1 | Trilho 2 |
|---|---|---|---|
| 1 | Oval | AND (fora) 13,72 s | BIA (dentro) 13,88 s |
| 2 | Oval | BIA (fora) 14,73 s | CAI (dentro) 12,32 s |
| 3 | Oval | CAI (fora) 13,02 s | AND (dentro) 12,92 s |
| 4 | 8 com ponte | AND 11,55 s | BIA 11,87 s |
| 5 | 8 com ponte | BIA 12,08 s | CAI 13,17 s, 2 saídas |
| 6 | 8 com ponte | CAI 11,68 s | AND 11,50 s |

- **Etapa 1 (Oval):** CAI 25,33 s, 11 pts com a melhor volta; AND 8; BIA 6.
- **Etapa 2 (8 com ponte):** AND 10; BIA 8; CAI 7 com a melhor volta.
- **Tabela final:** AND 18 e CAI 18, com 1 vitória e 2 pódios cada. O desempate foi pelo tempo total: AND 49,68 s contra CAI 50,18 s. BIA ficou com 14.
- **Recordes do Oval:** volta 4,03 s (CAI), 3 voltas 12,32 s (CAI).
- **Recordes do 8 com ponte:** volta 5,20 s (CAI), 2 voltas 11,50 s (AND).
- **Identidade da pista:** a mesma pista com outro nome e em outro lugar da mesa tem a mesma identidade; trocar uma peça muda.
- **Rodízio com 2, 4 e 5 pilotos:** cada piloto uma vez em cada trilho.
- **Salvar e recarregar:** o campeonato voltou com as 6 baterias.

### 19.10 Pilotos IA

No formulário de piloto há uma chave **Piloto IA** e, com ela ligada, uma régua de **qualidade de 1 a 100**. Piloto IA sem nome vira "Robô 1", "Robô 2"…

O texto embaixo da régua muda com a qualidade:

| Qualidade | Texto |
|---|---|
| até 20 | Iniciante: freia cedo e erra bastante |
| até 45 | Amador: anda seguro, às vezes passa do ponto |
| até 70 | Bom: entra forte nas curvas |
| até 90 | Experiente: quase no limite, raramente sai |
| acima | Profissional: no limite da aderência |

**Como a IA dirige.** Ela usa o mesmo botão que a gente, só segura e solta, sem trapaça. Olha 3,5 células à frente e acelera enquanto a velocidade for menor que a que ainda dá para frear antes da próxima curva:

```csharp
// sk = qualidade / 100
float Base(float sk)   => 0.82f + 0.33f * sk;                     // coragem: fração do limite da curva
float Spread(float sk) => 0.02f + 0.10f * (1 - sk);               // variação a cada sorteio
float Miss(float sk)   => 0.005f + 0.12f * Mathf.Pow(1 - sk, 1.5f); // chance de errar por sorteio
float ReslotDelay(float sk) => 1.4f - 0.9f * sk;                   // segundos até apertar Recolocar

void AiDrive(CarState c, int k, float dt, float sk)
{
    if (phase == Phase.Countdown) { c.held = true; return; }        // segura na luz vermelha, como gente
    if ((c.aiT -= dt) <= 0)                                         // sorteia de novo a cada 1,2 s
    {
        c.aiM = Random.value < Miss(sk) ? 1.3f + 0.1f * Random.value              // erro: entra forte demais
                                        : Base(sk) + (Random.value * 2 - 1) * Spread(sk);
        c.aiT = 1.2f;
    }
    if (c.mode == CarMode.Off) { c.held = false; if ((c.offT += dt) >= ReslotDelay(sk)) { c.offT = 0; Reslot(k); } return; }
    if (c.mode != CarMode.OnSlot || c.finish != null) { c.held = false; return; }
    float need = float.PositiveInfinity;
    for (float d = 0; d <= 3.5f; d += 0.1f)
    {
        var q = paths[k].At(Wrap(c.s + d, paths[k].Total));
        if (q.k == 0) continue;
        float v = Mathf.Sqrt(set.grip * q.grip / Mathf.Abs(q.k)) * c.aiM;
        need = Mathf.Min(need, Mathf.Sqrt(v * v + 2 * 20f * d));       // 20 cél/s²: quanto ele conta frear
    }
    c.held = c.v < need;
}
```

Chame `AiDrive` no começo do `Step`, antes de atualizar o acelerador, para cada carrinho com IA. `CarState` ganha `aiM`, `aiT` e `offT`, e o `RaceSim` ganha `ai[2]`, nulo para gente. O `RaceController` preenche `ai` com os pilotos da bateria.

**O que muda em volta:**
- **Controle do carrinho IA:** o botão vira só um mostrador ("IA pilotando · 85", borda tracejada) e ignora toque e tecla. O Recolocar fica desligado, porque a IA se recoloca sozinha.
- **Recordes:** a IA **não bate recorde da pista**, nem de volta, nem por trilho, nem de corrida. Recorde é coisa de gente. Ela guarda só o melhor pessoal dela. O aviso "Recorde da pista!" e a faixa "RECORDE" consideram só as voltas de gente.
- **Selo "IA 85":** aparece no cadastro e na tabela geral. A ficha da bateria mostra "IA · qualidade 85" no lugar das teclas.
- **Campeonato:** pode misturar gente e IA como quiser, ou ser só de IA, só para assistir.

**Calibração (HTML, 30 corridas de 5 voltas por qualidade, os dois carros iguais, sem colisão):**

| Qualidade | Oval: tempo médio | Oval: saídas por corrida | 8 com ponte: tempo médio | 8 com ponte: saídas por corrida |
|---|---|---|---|---|
| 1 | 28,09 s | 0,57 | 35,98 s | 0,80 |
| 25 | 26,66 s | 0,43 | 34,05 s | 0,73 |
| 50 | 24,72 s | 0,10 | 31,86 s | 0,27 |
| 75 | 23,39 s | 0,07 | 29,39 s | 0,10 |
| 90 | 22,28 s | 0,07 | 28,45 s | 0,07 |
| 100 | 21,60 s | 0,07 | 27,29 s | 0,03 |

A qualidade 100 anda perto do limite (o oval de 5 voltas a 115% dava 21,5 s). A qualidade 1 leva 30% a mais e sai da pista quase uma vez a cada corrida.

**Campeonato misto testado:** André (gente), Robô 1 (IA 100) e Robô 2 (IA 30) no Oval com 3 voltas. O recorde de volta ficou com o André (5,23 s), embora o Robô 1 tenha feito 4,10 s. A volta do Robô 1 ficou guardada como melhor pessoal dele.

### 19.11 Já implementado no projeto Unity

O campeonato e os pilotos IA já estão no projeto Unity deste repositório:

| Arquivo | O que faz |
|---|---|
| `Scripts/Champ/ChampData.cs` | Classes salvas (`Pilot`, `Stage`, `Heat`, `HeatResult`, `Championship`, `ChampStore`, `TrackRecords`). As contas em `Champ`: rodízio, resultado da etapa, tabela geral, identidade da pista, sigla, texto da qualidade e estimativa de duração. A leitura e gravação dos arquivos em `ChampFiles`. |
| `Scripts/Race/RaceSim.cs` | Ganhou `set` trocável, `cutoff`, `bestT`, `aiSkill[2]`, o evento `LapDone`, o `AiDrive` e o `HumanBest()`. |
| `Scripts/Race/RaceController.cs` | Virou `partial`. Ganhou as três abas (`OnMode(Mode)`), a IA no lugar do teclado, o aviso de recorde no controle e a faixa do campeonato. |
| `Scripts/Race/RaceController.Champ.cs` | A aba Campeonato inteira: montar, bateria, tabelas, recordes, pódio, histórico. Também pinta o carrinho na cor do piloto, com o mesmo desenho do `gen-texturas.js` gerado em tempo de execução. |
| `Scripts/Builder/BuilderPanel.cs` | Ganhou o enum `Mode { Build, Race, Champ }`, a terceira aba e o `ChampBox`. |
| `UI/Construtor.uss` | Estilos do campeonato. |

**Arquivos salvos** (`persistentDataPath/autorama/`): `pilotos.json`, `campeonatos.json` e `recordes.json`. Os três usam o `JsonUtility`, com listas no lugar dos mapas do HTML. O `JsonUtility` grava `null` como objeto vazio, por isso:
- `ChampStore.hasActive` diz se há campeonato ativo;
- um recorde com `t < 0` quer dizer "nenhum".

**Testes feitos na Unity:**
- **Identidade da pista:** igual à do HTML. Oval `a34f4cb9`, 8 com ponte `81546106`.
- **Campeonato só de IA (qualidades 30, 70 e 100), no Oval com 3 voltas e no 8 com ponte com 2 voltas:** a IA 100 venceu as duas etapas e ficou com 22 pontos; a IA 70 com 16; a IA 30 com 12. Ninguém saiu da pista.
- **JSON:** o campeonato salvo e relido voltou com as 6 baterias. Um campeonato sem bateria salva continua sem bateria salva depois da leitura.
- **Modo Play:** montar pelo formulário (gente + 2 IA), começar e largar funcionaram, com ficha da bateria, controle "IA PILOTANDO · 85" e carrinhos nas cores dos pilotos.

### 19.12 Corrida livre contra o robô

Na aba Corrida, logo abaixo de Largar, há uma chave **Jogador 2 é um robô**. Ligada, ela mostra a régua **Qualidade do robô** (1 a 100), com o mesmo texto do formulário de piloto. O robô é a mesma IA do campeonato (seção 19.10), sempre no trilho 2.

- **Salvo junto com os ajustes da corrida:** `RaceSettings` ganha `bot` (bool) e `botSkill` (int, padrão 60).
- **Vale na hora,** até no meio da prova. Ao entrar na aba Corrida, ou ao mexer na chave ou na régua:

```csharp
sim.aiSkill[0] = 0;
sim.aiSkill[1] = set.bot ? set.botSkill : 0;
if (!set.bot) sim.cars[1].held = false;     // desligou: solta o acelerador que a IA segurava
DrawPadHeads();
```

- **Controle do jogador 2:** vira "ROBÔ · TRILHO 2", com o botão de mostrador ("IA PILOTANDO · 80") e o Recolocar desligado.
- **Na Unity:** um `Toggle` e um `SliderInt` na seção CORRIDA do `RaceController.BuildUI`. O `DrawPadHeads` já trata o nome e o mostrador quando `aiSkill[k] > 0`; no nome, sem piloto do campeonato, use "ROBÔ · TRILHO 2".

**Teste (HTML):** Oval com 5 voltas, robô 80 contra o jogador 1 parado. O robô fez as 5 voltas em 22,65 s e o jogador 1 ficou no grid. Ao desligar a chave, o robô soltou o acelerador. Ao sair para o campeonato e voltar, a corrida livre continuou sem robô.

**Já está na Unity:**
- `RaceSettings.bot` e `RaceSettings.botSkill`;
- o `Toggle` e o `SliderInt` na seção CORRIDA;
- `RaceController.SetBot()`, chamado ao entrar na aba e a cada mudança. Ele só vale na aba Corrida.

No teste em modo Play (8 com ponte, robô 60), o robô fez 3 voltas sozinho, com melhor volta de 5,60 s, e o jogador 1 ficou no grid.

## 20. Celular em pé

No HTML, a mesma página vira a versão de celular quando a tela tem menos de 640 px de largura. Na Unity, trave a orientação em **Portrait** (Player Settings › Resolution and Presentation › Default Orientation) e use um segundo layout de UI para telas estreitas.

### 20.1 Construtor

| Área | O que tem |
|---|---|
| Topo | Abas (Construtor, Corrida, Campeonato), botão **Menu** e, embaixo, o aviso de circuito fechado/aberto |
| Meio | A mesa. Um dedo arrasta a vista e dois dedos dão zoom (pinça) |
| Embaixo | Desfazer / Refazer / Fechar circuito; a barra da peça tocada (Inverter, Remover, Sobe/Plana/Desce, Soltar); a faixa de peças com rolagem lateral |
| Menu | Gaveta que sobe de baixo com o resto do painel: resumo, minhas pistas, exportar, trocar o tipo da peça |

Na Unity: um `ScrollView` horizontal com os botões de peça e um `VisualElement` de gaveta animando `translate` de 100% para 0. Abrir uma pista ou largar fecha a gaveta.

### 20.2 Corrida

- O controle do jogador 2 fica em cima, **girado 180°**, e o do jogador 1 fica embaixo. Assim o celular fica deitado na mesa, com um jogador de cada lado. O botão **⇅ Frente** desvira o controle de cima (salvo no aparelho).
- Os dois aceleradores aceitam toques ao mesmo tempo. Na Unity, use `Input.touches`, ou um `PointerDown`/`PointerUp` por botão com o `pointerId`. O acelerador vale enquanto aquele dedo estiver no botão.
- Entre a mesa e o jogador 1 fica uma barra com **Largar** e o tempo da prova. No meio da prova, recomeçar pede dois toques, porque o botão fica perto do acelerador.
- **Pista girada:** se a área da mesa é mais alta que larga (mais de 15%) e a pista é mais larga que alta (mais de 15%), a câmera gira 90° e a régua some. Na Unity basta `camera.transform.rotation = Quaternion.Euler(90, 0, 90)` na câmera de cima e recalcular o enquadramento com largura e altura trocadas. Ao mudar o tamanho da tela durante a corrida, enquadre de novo.
- Teclas e atalhos ficam escondidos no celular.

## 21. A mesa cresce com a pista

Quando a pista passa da borda da mesa quadriculada, a mesa ganha células, com **1 de folga** além da pista e um máximo de 120 × 120. Ela nunca encolhe sozinha; para diminuir, use os campos de tamanho da mesa.

- **Passou da direita, ou do topo na Unity:** a mesa só aumenta naquele lado.
- **Passou da esquerda, ou de baixo na Unity (de cima no HTML):** a mesa começa na célula 0, então a pista inteira é **empurrada para dentro** por células inteiras. Assim a largada continua encaixada na grade. A vista anda junto (`TopDownCamera.Nudge`; no HTML, `view.x/y`), e nada pula na tela.
- **Quando:**
  - a cada edição (`Commit`);
  - ao abrir uma pista (`ShowTrack`, rascunho, biblioteca, exemplos, corrida, campeonato);
  - ao **soltar** a largada arrastada (`EndEdit`). Durante o arrasto a mesa espera, senão a pista fugiria do mouse.
- **Limite (120 × 120 células):** a pista não passa da mesa. `Commit` mede antes e depois da mudança (`Fits`: o tamanho que `Needed` pede, sem o limite, cabe em `BoardMax`); se cabia e deixou de caber, desfaz e avisa "Não cabe: a mesa vai até 120 × 120 células.". Vale para peça nova (frente e trás), inverter, rampa, girar a largada e fechar com Q. Arrastar a largada ignora a posição que levaria a pista para fora. Pista antiga que já passava continua editável. Teste: retas compridas em linha a partir do rascunho: entram 22, a 23ª é recusada (pista até y 116,5, mesa 118).
- **Desfazer:** a mesa entra no Ctrl+Z junto com a pista (o instantâneo do desfazer já guarda `mesa`). Desfazer a peça que fez a mesa crescer devolve a mesa ao tamanho anterior.

```csharp
// TrackBuilder
const int BoardMargin = 1, BoardMax = 120;
bool GrowBoard()
{
    var b = TrackLayout.Analyze(Origin, TrackLayout.Build(Origin, pieces)).bounds;   // já inclui meia largura da pista
    int dx = b.xMin < -0.01f ? Mathf.CeilToInt(-b.xMin) + BoardMargin : 0;
    int dz = b.yMin < -0.01f ? Mathf.CeilToInt(-b.yMin) + BoardMargin : 0;
    int w = boardSize.x + dx, h = boardSize.y + dz;
    if (b.xMax + dx > w + 0.01f) w = Mathf.CeilToInt(b.xMax + dx) + BoardMargin;
    if (b.yMax + dz > h + 0.01f) h = Mathf.CeilToInt(b.yMax + dz) + BoardMargin;
    w = Mathf.Min(w, BoardMax); h = Mathf.Min(h, BoardMax);
    if (dx == 0 && dz == 0 && w == boardSize.x && h == boardSize.y) return false;
    if (dx != 0 || dz != 0) { Origin = new Pose2(Origin.pos + new Vector2(dx, dz), Origin.heading); Shifted?.Invoke(new Vector2(dx, dz)); }
    boardSize = new Vector2Int(w, h);
    return true;
}
```

**Testes:**
- **HTML, oval:** 8 retas compridas para a direita levaram a mesa de 32 × 20 para 44 × 20. Virando para cima com 5 retas, a pista desceu 17 células e a mesa foi para 46 × 37. Desfazendo, a mesa voltou para 44 × 20.
- **Unity:** 8 retas levaram a mesa de 32 para 44. Virando e passando da borda, ela foi para 46 × 37. Saindo pela borda de baixo, a pista foi empurrada para cima e o aviso `Shifted` saiu a cada empurrão (é ele que move a câmera).

## 22. As duas pontas: encaixar na frente ou atrás da largada

A pista tem duas pontas: a **da frente** (o fim da pista, onde fica a seta amarela) e a **de trás** (a entrada da peça mais afastada atrás da largada, ou da própria largada, apontando para fora). O seletor **Frente ▸ / ◂ Trás** do painel de peças (HTML: no cabeçalho; tecla **E** nos dois) diz em qual delas a próxima peça encaixa. A ponta ativa tem a seta grande (no HTML ela pisca e a outra fica apagada; na Unity a outra é uma seta menor, `arrow2`). **A largada nunca sai do lugar.**

**Como fica guardado.** A largada continua sendo a peça 0 e a origem do layout. A lista de peças segue a ordem da volta: largada, peças da frente, peças de trás. As últimas `atras` (HTML `state.atras`; Unity `Tail`) peças da lista ficam **atrás** da largada: são posicionadas de ré a partir dela, e a última da lista encosta na largada. Num circuito fechado isso é a mesma volta de sempre. Por isso, ao fechar, `atras` volta a 0 (`settleBack` / `SettleTail`, a cada edição e ao abrir): a geometria é idêntica e corrida, campeonato, recordes e a identidade da pista não mudam.

```csharp
// TrackLayout.Build(origin, pieces, tail): frente a partir da origem, trás de ré a partir dela
int front = pieces.Count - tail;
/* ... frente como sempre, de 0 a front-1 ... */
var c = new Pose2(origin.pos, TrackMath.Normalize(origin.heading));
for (int i = pieces.Count - 1; i >= front; i--)
{
    var a = TrackMath.EntryFor(c, p.Def, p.dir);          // pose de entrada da peça que termina em c
    /* segmento: a = a, b = c, no chão */
    c = a;
}

// TrackMath: a peça percorrida de ré (curva espelhada)
public static Pose2 EntryFor(Pose2 c, PieceDef d, int dir)
{
    var e = PoseAt(new Pose2(c.pos, c.heading + 180f), d, -dir, 1f);
    return new Pose2(e.pos, e.heading + 180f);
}
```

(HTML: `layout(origin, pieces, nb)` e `backOf`.)

- **Fechou?** `Analyze(origin, segs, tail)` (HTML `ends`/`analyze`): a ponta da frente tem de chegar na **entrada da peça de trás mais afastada** (na largada, se não há peças atrás), no chão. As peças vizinhas na lista não contam como sobrepostas, menos a ponta da frente com a de trás enquanto abertas; a largada e a última de trás se encostam.
- **Encaixar.** Frente: como antes, no fim da frente (`FrontEnd`) ou depois da selecionada; se a selecionada está entre as de trás, a peça nova entra ali e `atras` sobe. Trás: entra no índice `FrontEnd` (antes das de trás já postas) e `atras` sobe. A peça selecionada continua a mesma.
- **Apagar.** `Del` apaga a selecionada (`atras` desce se era de trás). `⌫` sem seleção apaga a última da ponta ativa: a de trás mais afastada, se o seletor está em Trás.
- **Rampas não entram atrás:** a largada fica no chão, então `rise` ≠ 0 em peça de trás só avisa "Rampa não encaixa atrás da largada" (encaixar, trocar por rampa e o botão Sobe/Desce).
- **Fantasma** atrás: a peça espelhada (`-dir`) a partir da ponta de trás.
- **Fechar circuito (Q)** parte da ponta da frente e vai até a ponta de trás (`TrackCloser.Close(origin, frente, tras, preferBanked)`; HTML `Closer.close(origin, frente, banked, tras)`). A busca de ré começa no destino, que é a largada andada de ré pelas peças de trás, com as curvas espelhadas, em aritmética exata. As peças achadas entram entre a frente e as de trás. A busca roda aos poucos, com barra de progresso e botão **Cancelar (Esc)** (§17).
- **JSON.** O campo opcional `atras` (número) diz quantas das últimas peças de `pecas` ficam atrás da largada. Fora isso é o mesmo formato; sem o campo vale 0.
- **Mover e girar a largada** levam a pista toda (frente e trás), como antes.

**Testes feitos.**
- **HTML** (`ferramentas/teste-html.js`), oval de exemplo com uma reta comprida atrás da largada: a largada continuou em (8; 7,5; 0), as 12 peças da frente ficaram nas mesmas posições, a nova terminou na largada (de (4; 7,5) a (8; 7,5)) e a pista ficou aberta. Depois, uma curva atrás dela e desfazer, passo a passo, até o oval fechado. Pista nova com 3 peças atrás (reta, meia, meia) e 3 na frente (reta, curva, curva): `Q` fechou e `atras` voltou a 0. Importar JSON com `atras: 2`, `trackInfo` e `sanitize`, e remover as peças de trás.
- **Unity** (`script eval`, sem cena): largada + reta comprida + curva longa na frente e reta comprida + curva longa atrás. A abertura (gap) deu 11,7047, igual à do HTML (11,705), e o fechamento achou as mesmas 5 peças nos dois: reta comprida, curva longa, reta comprida, reta curta, curva longa.

---

## 23. Campeonato online

Quarta aba, **Online**: criar ou entrar numa sala, escolher a cor, conversar, o host escolher as pistas, **todos ficarem prontos** e correr o campeonato, com a tela do campeonato offline mais o chat. Por decisão do projeto, isto existe **só na Unity**: o HTML não tem a aba Online (exceção temporária à regra de HTML e Unity iguais).

### 23.1 Como funciona

- **Servidor de salas** (`servidor/servidor.js`, Node + `ws`): só repassa mensagens. Guarda as salas, os jogadores, o chat e a lista de pistas do host. Não roda física.
- **Entrar ou criar sala exige o nome** do jogador (1 a 20 caracteres, sem repetir dentro da sala). O cliente confere e o servidor também.
- **Sala pública ou privada.** A pública aparece na lista de salas; a privada só entra pelo código de 5 letras. As duas entram pelo código. O host muda a visibilidade quando quiser.
- **No lobby o visitante só escolhe a cor e fala no chat.** O **host** também escolhe as pistas (e as voltas de cada etapa) e a visibilidade. O servidor recusa a mesma ação vinda de um visitante (`host`).
- **Cor**: as 8 do campeonato (`Champ.Colors`), uma por jogador. Quem entra recebe a primeira livre; escolher uma já usada dá `cor-usada`.
- **Host que sai**: o jogador mais antigo vira host. Ele só tem o resumo das etapas, então reencontra as pistas pela identidade (`Champ.TrackHash`) entre as que tem no computador e tira as que não achar (`AdoptStages`). Sala vazia é apagada.
- **Cheia**: 8 jogadores (`MaxPlayers`). Máximo de 12 etapas, cada uma com até 100 KB de JSON e de 1 a 30 voltas.
- **Pronto.** Cada visitante aperta **Estou pronto** (o host está sempre pronto). Mexer nas etapas zera o "pronto" de quem já tinha confirmado (o servidor avisa no chat). O host só larga com **pelo menos 2 pilotos, 1 etapa e todos prontos**; o servidor confere de novo (`poucos`, `sem-etapas`, `nao-prontos`).
- **Largar.** O host manda as regras (os ajustes da aba Corrida: velocidade, rampa, aderência, colisão). O servidor entrega a **todos** os pilotos (na ordem do rodízio), as regras e as pistas com o JSON (`started`); a sala passa a `racing` e ninguém mais troca de cor. É o mesmo campeonato do offline (`Champ.MakeHeats`: N baterias por etapa, cada piloto uma vez em cada trilho). Com o campeonato andando ainda dá para **entrar**: quem já era piloto volta ao mesmo lugar, e os outros assistem (seção 41).
- **Acabou ou desistiu.** O host manda `end` e todos voltam ao lobby (`lobby`), com o "pronto" zerado. Se o **host sai** no meio, o próximo vira host e a bateria da vez recomeça (seção 41). Se um **visitante sai**, o campeonato segue: o carrinho dele fica parado e a bateria dele vale como não terminada (e se os dois da bateria saíram, o host a grava sozinho como não terminada).

### 23.2 Protocolo

JSON de uma linha por mensagem WebSocket, com o tipo em `t`. Classes em `Online/OnlineProtocol.cs` (o `JsonUtility` não faz herança: `NetMsg` junta tudo o que o servidor manda; `NetOut`, `NetOutStages`, `NetOutSnap` e `NetOutEv` são o que o cliente manda).

| Cliente → servidor | Campos | Quem pode |
|---|---|---|
| `create` | `name`, `roomName` (opcional), `pub` | qualquer um |
| `join` | `name`, `code` | qualquer um |
| `list` | | qualquer um |
| `color` | `color` (`#RRGGBB` da paleta) | todos na sala, só no lobby |
| `chat` | `text` (até 200; 5 mensagens a cada 3 s) | todos na sala |
| `ready` | `ready` | visitantes, só no lobby |
| `stages` | `stages`: `[{ name, laps, hash, json }]` | **só o host**, só no lobby |
| `visibility` | `pub` | **só o host** |
| `start` | `name`, `vmax`, `ramp`, `grip`, `collide` | **só o host**, com todos prontos |
| `end` | `text` | **só o host**, no campeonato |
| `in` | `held`, `re` (contador de "recolocar"), `gp`, `tb`, `ts` (relógio do visitante, ms) | visitantes, no campeonato; vai **só para o host**, até 120 por segundo |
| `snap` | `b`: o snapshot em binário, base64 (`NetSync.Encode`; seção 41) | **só o host**; repassado a todos os outros (até 16 KB) |
| `ev` | `k` (`res`, `reset` ou `sync`), `hi`, `heatRes[2]`; no `sync`: `to`, `heats`, e `title`/`rules`/`pilots`/`stages` | **só o host**; repassado a todos os outros, ou só a `to` |
| `sync` | | visitantes, no campeonato; vai só ao host com `from`, um por segundo |
| `pistas` | | visitantes, só no lobby; o servidor responde com o desenho das etapas, um por segundo (protocolo 6, seção 23.4) |
| `leave`, `ping` | | |

| Servidor → cliente | Campos |
|---|---|
| `hello` | `id` |
| `joined` | `you` (meu id), `room`, `chat` (últimas 50) |
| `room` | `room`: `code, name, pub, host, max, state, players[{id,name,color,ready}], stages[{name,laps,hash}]` (sem o JSON das pistas) |
| `rooms` | `rooms`: `[{ code, name, host, players, max, stages }]` (só as públicas em `lobby`) |
| `chat` | `name`, `color`, `text`, `time`; ou `sys: true` (aviso do servidor) |
| `started` | `title`, `rules`, `pilots[{id,name,color}]`, `stages[{name,laps,hash,json}]` |
| `lobby` | `text`: o campeonato acabou ou foi interrompido; todos voltam ao lobby |
| `in` | `from` (id de quem mandou), `held`, `re`, `gp`, `tb`, `ts` (só o host recebe) |
| `sync` | `from`: quem pediu o campeonato (só o host recebe) |
| `pistas` | `stages[{name,faixas,hash,json}]`: o desenho das etapas, para quem pediu |
| `snap`, `ev` | os do host, como foram mandados |
| `error` | `code`, `text` (em português, para mostrar ao jogador) |

Códigos de erro: `nome`, `sem-sala`, `cheia`, `nome-usado`, `andamento`, `cor`, `cor-usada`, `host`, `etapas`, `poucos`, `sem-etapas`, `nao-prontos`, `regras`, `rapido`, `sala`, `cheio`, `versao`, `muitas-conexoes`, `muitas-salas`, `json`, `tipo`.

### 23.3 Servidor

```
cd servidor
npm install
npm start          # ws://localhost:8080 (variável PORT muda a porta)
npm test           # 36 verificações com vários clientes simulados
```

- **Versão do protocolo.** A primeira mensagem do cliente é `hello` com `ver` (`OnlineClient.Protocol`, hoje 2; no servidor `PROTOCOL`). Versão diferente, ou qualquer outra mensagem antes do `hello`, dá o erro `versao` ("Atualize o jogo") e derruba a conexão. Mude o número nos dois lados sempre que o formato das mensagens mudar.
- **Limites por endereço:** 20 conexões abertas (`muitas-conexoes`) e 6 salas criadas por minuto (`muitas-salas`). Atrás de proxy, o endereço vem de `fly-client-ip` ou `X-Forwarded-For`; isso só vale com `TRUST_PROXY=1` (o `Dockerfile` e o `fly.toml` já ligam).

- Mensagem de até 2 MB; o servidor derruba quem não responde a um ping de 15 s e tira o jogador da sala.
- `/saude` (HTTP) responde `ok salas=N protocolo=P`. Com SIGTERM ou SIGINT (Fly, Render, Docker, Ctrl+C) o servidor fecha as conexões e sai na hora.
- O servidor precisa estar rodando antes de criar ou entrar. Sem ele, a aba avisa (balão, barra de status e texto no topo) com o endereço usado e o comando para subi-lo.
- Sem TLS: para jogar pela internet, ponha atrás de um proxy que dê `wss://` (o campo **Servidor** da aba aceita `wss://…`). O endereço fica em `PlayerPrefs` (`autorama.online.servidor`), junto com o último nome usado (`autorama.online.nome`). Padrão: `ws://localhost:8080`.
- Limites contra abuso: 500 salas, cor só da paleta, texto do chat limpo de controles, tipos de mensagem só os da tabela.

### 23.4 Unity

- **`OnlineClient`** usa `System.Net.WebSockets.ClientWebSocket` (não funciona em WebGL). A rede roda em tarefas com `ConfigureAwait(false)` e só põe eventos numa fila; **`Pump()` entrega tudo na thread principal**, chamado a cada quadro por `RaceController.Update` (`OnlineTick`). Cada conexão tem uma geração: o que sobrou de uma conexão fechada é descartado. Um envio por vez (fila de saída + `SemaphoreSlim`), porque o `ClientWebSocket` não aceita dois `SendAsync` juntos. Conectar tem limite de 8 s.
- **Conexão preguiçosa:** só conecta quando o jogador cria, entra ou atualiza a lista (`WhenConnected`). Sair da sala fecha a conexão.
- **`BuilderPanel`:** `Mode.Online` e a aba **ONLINE** (fonte das abas 10 px, para caberem as quatro). `RaceMode` é só "os carrinhos andam": Corrida, Campeonato e a aba Online **durante o campeonato online** (`OnlineRacing`, ligado por `SetOnlineRacing`). `Locked` é "não é o construtor" (nada de editar a pista, atalho Q, célula sob o mouse), e `EditLocked` substitui o antigo `InRace` no `BuilderInput`. Com o campeonato online andando não dá para trocar de aba (aparece um aviso); só sair da sala ou terminar.
- **`RaceController.Online.cs`** monta a aba, no mesmo estilo da aba Campeonato: tela de entrada (servidor, nome, criar, código, salas públicas) e tela do lobby (sala e código com **Copiar**, pilotos com "✓ pronto", cores, etapas com a lista de pistas do host, chat, **Estou pronto** / **Começar campeonato**, sair). No lobby a pista do construtor fica só de fundo e os carrinhos parados no grid.
- **`RaceController.OnlineRace.cs`** é a corrida online (seção 23.5); **`NetSync`** (`Online/NetSync.cs`) copia o estado de um carrinho do `RaceSim` para o snapshot e de volta.
- **`RaceSim.Mirror(fase, tempo, vencedor)`:** o visitante copia esses três valores (que têm `set` privado) do host.
- **Rich text:** nomes e mensagens dos outros passam por `Safe` (`<` vira `<` + espaço de largura zero), para ninguém mudar o visual do chat com `<b>`, `<size>` etc. Vale também para o nome dos pilotos, do campeonato e das etapas que chegam em `started`.
- **USS:** `.chat-log`, `.chat-line`; as abas ficaram com `font-size: 10px`.
- **Desenho das etapas no lobby (protocolo 6):** o resumo da sala não leva o JSON das pistas, então o visitante via só os nomes. Agora cada etapa do visitante tem a miniatura (`TrackThumb`), que vem de `StageTrack`: primeiro o cache `stageTracks` (por identidade), depois a biblioteca daqui (`Options()` com `Champ.TrackHash(Adapted(pista, faixas))` igual ao hash da etapa, como no `AdoptStages`). As que faltam são pedidas com `pistas` (`AskPistas`: de novo só se a falta mudou ou depois de 5 s). No Node o servidor responde com o que guarda das etapas (um pedido por segundo; só no lobby; o host não pede). Na Steam o visitante manda o pedido ao dono do lobby, e o `SteamTransport` do host responde com uma mensagem `pistas` por etapa (para nenhuma passar do `MaxReliable`), um pedido por segundo por visitante (`pistasAt`). Nada vindo da rede é confiado: `OnPistas` só guarda a pista se `Champ.TrackHash` dela bater com o hash.
- **Clicar na miniatura ou no nome de uma etapa** (host e visitante, só no lobby) abre a pista na mesa (`OpenStageOnTable`: `builder.Load` + `FrameTrack`, com aviso). O `Load` passa pelo desfazer, então Ctrl+Z volta a pista de antes. Os botões do host (voltas, ▲ ▼ ✕) ficam fora da área do clique.
- **Listas com rolagem:** além de etapas, pistas disponíveis e sugestões, agora também a lista "Sugerir uma pista ao host" (a biblioteca inteira do visitante, a que mais crescia), as salas públicas e as pistas do campeonato na corrida ficam numa `Caixa` (`ScrollView` `.lista-pistas`, até 300 px). A `.lista-pistas` ganhou borda, cantos, fundo e `overflow: hidden`, como a lista de amigos: o que passa é cortado na borda. Vale para todas as `Caixa` (também a biblioteca e o campeonato offline).
- Teste: `npm test` com os casos novos ("o visitante recebe o desenho das etapas", "pedido do desenho limita o ritmo", "o host não pede o desenho"), tudo certo; `OnlineSmokeTest` com o protocolo 6, tudo ok; a identidade sobrevive à ida e volta pelo JSON (`TrackHash(FromJson(ToJson))`) nas 43 pistas da biblioteca, com 2, 4 e 8 trilhos. Recompilado sem erros. Não visto no Play nem testado na Steam.

```csharp
// OnlineClient: o que o jogo usa
var net = new OnlineClient();
net.Opened += () => net.Send(new NetOut { t = "create", name = "Ana", roomName = "Sala da Ana", pub = true });
net.Message += m => { if (m.t == "joined") room = m.room; };
net.Closed += motivo => Debug.Log(motivo);
net.Connect("ws://localhost:8080");
// a cada quadro, na thread principal:
net.Pump();
```

### 23.5 A corrida online

**Host autoritativo.** O host roda o `RaceSim` de verdade; os visitantes mandam só o botão e rodam o mesmo `RaceSim` como predição, corrigida pelo host. A tela é a do campeonato offline (`DrawRun`: cartão da bateria com os dois trilhos, placar ao vivo, tabela da etapa, tabela geral, lista de etapas), com três diferenças: o **chat** entra logo abaixo do placar, não há **recordes** (cada computador tem os seus) e os botões são do host. Só o host vê **Largar (Enter)**, **Salvar e seguir (Enter)**, **Correr de novo** e **Voltar ao lobby**; os visitantes veem "Aguardando o host".

| Constante | Valor |
|---|---|
| Snapshot na corrida (`SnapFast`) | 1/30 s (largada e prova) |
| Snapshot parado ou encerrado (`SnapSlow`) | 0,25 s |
| Tolerância do carro próprio (`NetSync.OwnTolerance`) | 1,5 células |
| Correção suave por snapshot (`NetSync.Blend`) | 25% do erro |
| Repetição do botão do visitante (`HeldRefresh`) | 0,25 s |
| Botão sem notícia vira solto (`InTimeout`) | 1 s |
| Host larga / salva sozinho (`AutoStart` / `AutoSave`) | 10 s / 10 s |
| Entradas por segundo de cada visitante (servidor) | 120 |

**Fluxo de uma bateria.**
1. `started` chega a todos. Cada um monta o mesmo `Championship` (pilotos com o id da sala, regras, etapas, `Champ.MakeHeats`) e a bateria da vez é `Champ.CurrentHeat`. `UseChampTrack` carrega a pista e as regras; o carrinho de cada piloto ganha a cor dele (`CarTexture`).
2. Quem está na bateria vê só o **seu** controle (acelerar com as teclas de acelerar de qualquer jogador, por padrão **A**, **L** ou **↑**; recolocar com as de recolocar, **Espaço** por padrão; ou o mouse no botão). Quem não está só assiste (a câmera segue o trilho do jogador se ele está na bateria).
3. **Visitante:** `sim.cars[meu].held` vale na hora (predição) e o estado do botão vai ao host (`in`) a cada mudança e a cada 0,25 s. "Recolocar" usa um contador (`re`): o host só recoloca quando o contador sobe.
4. **Host:** junta o botão de cada trilho (o dele, ou o último `in` de quem está na sala; quem saiu fica sem acelerar), roda o `Step` e manda o snapshot (`NetSync.Pack`: fase, relógio, vencedor e os dois carrinhos inteiros; cerca de 1,2 KB, ~35 KB/s por visitante).
5. **Aplicar o snapshot** (`NetSync.Apply`): fase, relógio e vencedor sempre; o carrinho do outro piloto, por inteiro; o **meu** carrinho só se a predição se afastou mais que 1,5 célula ou o modo (no trilho, fora, voltando) é outro. Se não, fica a predição (senão a latência faria o carrinho "andar para trás" a cada snapshot) e só o placar (voltas, saídas, toques, melhor volta, chegada) vem do host. Snapshot de outra bateria é ignorado (`hi`).
6. A bateria acaba (`Done`). O host aperta **Salvar e seguir**: grava o resultado (`HeatResult` sem recordes), manda `ev res` (a bateria e os dois resultados) e carrega a próxima. Os visitantes aplicam o mesmo resultado e carregam a mesma bateria. **Correr de novo** manda `ev reset`.
7. Acabadas as baterias, o cartão vira o pódio e os prêmios (`DrawPodium`) e o host manda `end`.

```csharp
// Visitante: o snapshot do host vira o estado do RaceSim local
NetSync.Apply(snap, sim, ownLane);          // ownLane: 0, 1, ou -1 se só assiste
// Host: o que mandar a cada 1/30 s
net.Send(new NetOutSnap { snap = NetSync.Pack(sim, heatIndex) });
```

**Cuidados.**
- O `RaceController` usa `ActiveChamp` (o campeonato online, se houver; senão o offline) e `ChampLike` (aba Campeonato **ou** campeonato online) no lugar de `store.Active` e `panel.ChampMode` na tela, no placar, nos controles, no status e no banner. O `OnLapDone` continua só no offline; no online o aviso de recorde sai do `OnlineLapFlash` (seção 39).
- Com o campeonato online, o `Update` vai para `OnlineRunUpdate`; `OnlineExitRun` devolve a tela do campeonato à aba Campeonato (`cRun` troca de pai) e restaura a mesa.
- Os recordes da pista são gravados no campeonato online, por todos, cada um no seu `recordes.json` (seção 39).

### 23.6 Testes feitos

- **Servidor** (`npm test`, Node 22, clientes `ws`, 36 verificações; as 4 últimas são versão do protocolo e limites por endereço): criar sem nome é recusado; sala pública na lista e privada fora dela; entrar pelo código sem diferenciar maiúsculas; nome repetido recusado; cor fora da paleta e cor já usada recusadas; chat chega a todos com nome e cor; chat vazio ignorado; limite de ritmo; visitante não escolhe pistas; etapa inválida (hash, JSON grande, 13 etapas) recusada; sala cheia (8) recusa; host sai e o próximo vira host; sala vazia apagada; JSON quebrado e tipo desconhecido não derrubam o servidor. **Corrida:** começar sozinho, sem pistas ou sem todos prontos é recusado (com os nomes de quem falta); mexer nas pistas zera o "pronto" (o host é sempre pronto); visitante não começa; regras fora dos limites recusadas; `started` igual para todos, com pilotos na ordem, regras e o JSON; ninguém entra nem troca de cor com o campeonato andando; `in` vai só ao host, com o `from`, e é limitado (119 de 150); `snap` e `ev` só valem do host e vão a todos menos a ele; snapshot grande demais é descartado; só o host encerra; o fim zera o "pronto"; host que sai encerra o campeonato; visitante que sai não derruba.
- **Cliente Unity** (`OnlineSmokeTest`, no Editor, contra o servidor de verdade): as regras do lobby pelo `JsonUtility` (18 verificações), o fluxo pronto → largar → `in` → `snap` → `ev` → fim (16) e a **sincronização** (6): host e visitante (80 ms de ida e 80 ms de volta, snapshots a 30 Hz, o visitante acelera e solta o carro 0 e recoloca quando sai da pista) rodam a corrida de 3 voltas no oval até o fim: mesma fase, vencedor, voltas, saídas, toques, chegada e melhor volta nos dois carros (45,2 s, vencedor carro 1, 32 recolocações); desvio máximo 0,89 célula no carro próprio e 0,90 no outro.
- **Tela** (Play mode, com a Unity de host e um visitante-robô em Node): lobby do host com "Começar campeonato" liberado só com o robô pronto ("Todos prontos: 2 pilotos · 2 etapas · 4 baterias"); a largada para os dois; o robô recebeu os snapshots (fase 0 → 1 → 2 → 3, cerca de 26 por segundo na prova) e o `ev res` com os resultados `[5 voltas 32,00 s]` e `[5 voltas 55,88 s]`; a bateria 2 com os trilhos trocados (Hugo no trilho 2, tabela da etapa "1 de 2 baterias"); **Encerrar campeonato** levou os dois ao lobby com o "pronto" zerado. A tela do campeonato offline continua igual (cartão da bateria, botão Largar e a dica).

### 23.7 Colocar o servidor no ar

O servidor é um processo Node só, com o estado das salas na **memória**: rode **uma única instância** (reiniciar derruba as salas abertas). Para jogar pela internet ele precisa de `wss://`; o jogo aceita `wss://` no campo **Servidor**.

**Fly.io (região `gru`, São Paulo).** Já existem `servidor/Dockerfile`, `.dockerignore` e `fly.toml` (uma máquina `shared-cpu-1x` de 256 MB, sempre ligada, verificação em `/saude`, `TRUST_PROXY=1`, TLS pelo Fly).
```
cd servidor
fly auth login
fly launch --no-deploy --copy-config      # troque "app" no fly.toml por um nome livre
fly deploy
```
Depois do deploy, escreva o endereço (`wss://SEU-APP.fly.dev`) em `OnlineClient.ProductionServer`: nos builds ele vira o padrão do campo **Servidor**; no Editor o padrão continua `ws://localhost:8080`.

**VPS qualquer.** `docker build -t autorama-servidor servidor && docker run -d --restart=always -p 127.0.0.1:8080:8080 autorama-servidor`, com o Caddy na frente (`seu.dominio { reverse_proxy 127.0.0.1:8080 }`; ele cuida do certificado e do WebSocket).

**Só para testes, de graça:**
- **Túnel da Cloudflare, do seu PC (sem conta):** `npm start` em `servidor/` e, noutro terminal, `cloudflared tunnel --url http://localhost:8080`. Ele imprime um `https://xxxx.trycloudflare.com`; no jogo, use `wss://xxxx.trycloudflare.com`. O endereço muda toda vez e só vale com o PC ligado.
- **Render, plano grátis:** `render.yaml` na raiz do repositório (Node 22, `rootDir: servidor`, região `virginia`, a mais perto do Brasil entre as do Render, verificação em `/saude`, `TRUST_PROXY=1`, sem deploy automático). No painel do Render: New > Blueprint, escolha o repositório, depois Manual Deploy. Endereço: `wss://autorama-servidor.onrender.com` (ou o nome que o Render der). O grátis dorme depois de 15 min sem tráfego (as mensagens do WebSocket contam) e leva perto de 1 min para acordar, mais que os 8 s do `ConnectTimeoutMs`: abra `https://…/saude` no navegador antes de entrar. Dormir apaga as salas.
- **Oracle Cloud, Always Free:** VM Arm (A1) de graça para sempre, com região em São Paulo, usando o caminho da VPS acima; a região é escolhida no cadastro e às vezes falta máquina A1.

**No ar hoje (teste):** `autorama-servidor` no Render grátis, criado pelo painel (Web Service, repositório público por URL, branch `mobile` (antes `carreira-cenas`), Docker com a pasta `servidor`, região Virgínia, verificação `/saude`; sem deploy automático: novo código só com Manual Deploy no painel). Endereço `wss://autorama-servidor.onrender.com`, que é o `OnlineClient.ProductionServer`. Para endereços `.onrender.com` o cliente espera até 90 s na conexão (`SleepyTimeoutMs`), o tempo de o serviço acordar. Teste: `/saude` respondeu `ok salas=0`, e um cliente `ws` em Node recebeu `hello` com `ver` 8 e a lista de salas.

**Barato e sempre ligado:** o Fly.io acima (sem plano grátis para conta nova; `shared-cpu-1x` de 256 MB, perto de US$ 2 por mês, em `gru`).

**Escolha a região perto dos jogadores:** cada comando do visitante passa pelo servidor até o host, e o snapshot faz o caminho de volta.

### 23.8 Próximos passos

1. Histórico no campeonato online (os recordes já são gravados: seção 39).
2. Expulsar jogador.
3. (Feito na seção 41: snapshot binário, latência pelo eco, host que passa adiante, voltar de uma queda e assistir.)

---

## 24. Steam (teste com o Spacewar)

Branch `steam-spacewar`. A Steam no lugar do servidor Node: o lobby faz de sala e as mensagens diretas entre os jogadores fazem a corrida. A aba Online escolhe a rede com o botão **Jogar pela Steam (sem servidor)**; o nome do jogador é o da conta Steam. Os testes usam o app de teste da Valve (**Spacewar, AppId 480**), que roda sem pagar nada e fora da loja. O servidor Node continua valendo para quem não usa a Steam.

### 24.1 Preparação

- **Pacote:** Steamworks.NET `2025.165.0` (UPM por git, em `Packages/manifest.json`; já traz a `libsteam_api.dylib` universal, arm64 e x86_64). Para atualizar, troque o número da tag.
- **`steam_appid.txt`** na raiz do projeto, com `480`. Sem ele a Steam recusa o jogo fora da loja. Num app seu, troque pelo AppId e **não** distribua esse arquivo nos builds.
- **Cliente da Steam aberto e logado** na máquina (o `SteamBoot` avisa em português quando não está).
- **Spacewar é compartilhado:** muita gente testa nele. Por isso todo lobby nosso leva o dado `autorama=1` e a versão do protocolo, e toda busca filtra por isso.

### 24.2 Camadas (`Assets/Autorama/Scripts/Online/Steam`)

| Classe | O quê |
|---|---|
| `SteamBoot` | `Init` (`SteamAPI.InitEx`, com a causa da falha em português), `Tick` (`RunCallbacks`, a cada quadro), `Shutdown`, nome e id da conta, AppId |
| `SteamLobbyClient` | O lobby como sala do campeonato: criar, procurar, entrar, sair, dados, membros, chat |
| `SteamLoopback` | Par de conexões da Steam no mesmo processo (`CreateSocketPair`), para testar o envio e a leitura das mensagens da corrida |

**Mapa do servidor Node para a Steam**

| Servidor Node | Steam |
|---|---|
| sala pública (aparece na lista) | lobby `Public`; busca com `pub=1` |
| sala privada (só pelo código) | lobby `Invisible`; busca com `code=XXXXX` |
| código de 5 letras, nome, etapas, estado | dados do lobby (`code`, `name`, `stages`, `state`, `pub`, `ver`), só o dono escreve |
| cor e "pronto" de cada jogador | dados do membro (`color`, `ready`), cada um escreve os seus |
| chat | `SendLobbyChatMsg` (UTF-8, o autor volta no callback) |
| host | dono do lobby (`GetLobbyOwner`); se ele sai, a Steam elege outro |
| `in` / `snap` / `ev` | mensagens de conexão (`SendMessageToConnection` / `ReceiveMessagesOnConnection`), o botão confiável e o snapshot sem confiabilidade |
| nome do jogador | nome da conta (`GetPersonaName`) |

```csharp
SteamBoot.Init();
var lobby = new SteamLobbyClient();
lobby.Created += ok => { if (ok) lobby.SetMyData("color", "#2563EB"); };
lobby.Chat += (quem, texto) => Debug.Log($"{quem.name}: {texto}");
lobby.Create("Minha sala", pub: true);        // ou lobby.Search() / lobby.Search("QYQH3") e lobby.Join(id)
// a cada quadro:
SteamBoot.Tick();
```

### 24.3 Testes

**Sozinho, com uma conta** (`SteamSpacewarTest.Run`, no Editor com a Steam aberta):
```
unity command script eval 'Autorama.SteamSpacewarTest.Run(); return Autorama.SteamSpacewarTest.Last;'
```
Resultado desta etapa, com a conta real (24 verificações, todas passaram): a Steam inicia e o app é o 480; criar lobby público e o criador ser o dono; dados do lobby gravados e alterados só pelo dono; cor, pronto e nome do membro; o lobby aparece na lista (a busca pode precisar de 1 a 2 tentativas, a lista demora alguns segundos para enxergar um lobby novo) com nome, jogadores, máximo, etapas e host; chat com UTF-8 e `<b>` voltando inteiro e com o autor; lobby privado achado só pelo código e fora da lista pública; sair do lobby; e, pelo par em loopback, o botão (`in`, confiável), o snapshot (737 bytes parado, 1,2 KB na prova, não confiável) e o `ev` chegando iguais, ida e volta. Mensagens não confiáveis de 1200, 1500 e 4000 bytes chegaram inteiras **no loopback**, que não passa pela rede: na rede de verdade a Steam fragmenta mensagens grandes sem confiabilidade e perde a mensagem toda se um pedaço se perder, então vale manter o snapshot pequeno (seção 23.8, item 2) ou mandá-lo confiável.

**Com duas contas** (o que a camada ainda não prova: chegada entre jogadores de verdade):
1. Máquina A (conta 1): `Autorama.SteamSpacewarTest.HostManual("Sala de teste", true)` e depois `Autorama.SteamSpacewarTest.ManualLog` mostra o código.
2. Máquina B (conta 2, outra Steam, com este mesmo projeto): `Autorama.SteamSpacewarTest.JoinManual("")` entra na primeira sala pública, ou `JoinManual("CODIGO")`.
3. Dos dois lados: `ManualSay("oi")`, `ManualReady(true)`, e conferir `ManualLog` (jogadores com ✓, o dono marcado como host, o chat do outro lado).
4. `ManualStop()` para sair.

### 24.4 A aba Online sobre a Steam (transporte)

A aba (`RaceController.Online*.cs`) fala com a rede só por `IOnlineTransport` (`Connect`, `Send`, `Pump`, eventos `Opened`/`Closed`/`Message`), com as mesmas mensagens (`NetOut…` para enviar, `NetMsg` para receber). Duas implementações:

| | `OnlineClient` | `SteamTransport` |
|---|---|---|
| Rede | WebSocket até o servidor Node | Lobby da Steam + mensagens diretas (`SteamNetworkingMessages`, Datagram Relay) |
| "Servidor" | `servidor/servidor.js` | cada cliente, em cima do lobby (o dono do lobby é o host) |
| Nome | o jogador digita | **o da conta Steam** (o campo fica desligado) |

`SteamTransport` usa um `ILobbyBackend` (`SteamBackend` na Steam de verdade; `FakeLobbyHub`/`FakeBackend`, no Editor, para testar vários jogadores num processo só). O que o servidor Node confere, o transporte confere em quem manda, e os outros só confiam no dono do lobby.

- **Sala:** `create` cria o lobby (público: aparece na lista; privado: tipo *Invisible*, só pelo código). O código de 5 letras, o nome, o estado, as etapas (resumo em JSON em `stl`) e a visibilidade são dados do lobby, que só o dono escreve. `join` busca pelo código, confere o estado (`andamento`) e a lotação (`cheia`) e entra.
- **Cor, pronto e nome:** cor e pronto são dados do próprio membro; o nome vem de `GetPersonaName`. O "pronto" vale para uma **época**: o lobby guarda `epoch` (começa em 1; `0` é "não pronto") e o jogador grava a época em que confirmou. Mexer nas etapas sobe a época e zera todos sem precisar escrever nos dados dos outros.
- **Largar (host):** confere 2 pilotos, 1 etapa, todos prontos e as regras; manda `started` (pilotos, regras e as pistas **com o JSON**) a cada visitante por mensagem direta confiável (até 500 KB) e grava `state=racing`. O lobby **continua aberto** (seção 41): quem cai volta com o mesmo SteamID, e outros entram para assistir.
- **Corrida:** `in` vai do visitante ao dono (confiável, sem *nagle*, e o id vem de quem mandou, não do texto); `snap` do dono a todos, sem confiabilidade; `ev` e `lobby` do dono a todos, confiáveis. Só se aceita `snap`/`ev`/`started`/`lobby` do dono, e conversa direta só de quem está no lobby (`AcceptSessionWithUser` confere).
- **Fim:** `end` manda `lobby` a todos, volta `state=lobby` e sobe a época. Se o **host sai** no meio, o novo dono do lobby (a Steam escolhe) assume a corrida (`AdoptRaceHost`, seção 41). Se só um visitante sai, o campeonato segue.
- **Host novo no lobby:** o novo dono perde o JSON das pistas (o lobby guarda só o resumo): a aba reencontra as pistas pelo hash e as reenvia (`AdoptStages` agora sempre chama `SendStages`, com os dois transportes).
- **Chat:** `SendLobbyChatMsg`; não há histórico para quem entra depois (o servidor Node guarda as últimas 50).
- **Botão na aba:** ligar **Jogar pela Steam** inicia a Steam (se falhar, desliga e avisa, por exemplo "O cliente da Steam não está aberto"), mostra o nome da conta e esconde o endereço do servidor. A escolha fica em `PlayerPrefs` (`autorama.online.steam`).

**Convidar amigos** (só com a Steam ligada, dentro da sala, no lobby):
- **Convidar amigos (Steam):** abre a janela de convite da Steam (`ActivateGameOverlayInviteDialog`). O overlay só existe no jogo instalado, **não no Editor**.
- **Amigos online** (lista dentro do jogo, funciona no Editor): os amigos da conta que estão online e ainda não estão na sala, com **Convidar** (`InviteUserToLobby`; vira **Convidado ✓**). **Atualizar** relê a lista. O convite aparece na Steam do amigo; ao aceitar com o jogo aberto, a Steam avisa (`GameLobbyJoinRequested`) e a aba liga a Steam, abre a aba Online e entra no lobby sozinha (`JoinById`). Com o jogo fechado, a Steam abre o jogo com `+connect_lobby <id>` na linha de comando e a aba entra assim que inicia. O lobby precisa ser do Autorama (`autorama=1`, mesma versão do protocolo) e estar em `lobby`; com o campeonato andando ele nem aceita mais ninguém.
- **A lista rola sozinha:** o título mostra quantos são (`AMIGOS ONLINE · 26`) e as linhas ficam num `ScrollView` com a classe `.friends-scroll` (altura máxima `240px`, `overflow: hidden`, borda e fundo escuro), então o que passa da caixa é cortado e se rola com a roda dentro dela. A lista mostra todos os amigos (antes eram só os 20 primeiros). Ao convidar, a lista é redesenhada e volta à mesma posição de rolagem. Teste (Play mode, 40 linhas falsas com as mesmas classes): caixa com 240 px de altura, conteúdo de 1.415 px, barra de rolagem visível.
- Quem convida pode ser qualquer um da sala (não só o host).

### 24.5 Testes do transporte

`SteamTransportTest.Run` (Editor): `script eval 'Autorama.SteamTransportTest.Run(); return Autorama.SteamTransportTest.Last;'`.

- **Mundo falso, três jogadores** (a mesma lista de regras do `npm test`): conectar; lista vazia; criar sala (host, 1ª cor, nome da conta, código); sala pública na lista; código errado e maiúsculas; cor inválida e cor usada; chat com texto limpo, nome e cor, e limite de ritmo; visitante não escolhe pistas; resumo das etapas com os hashes conhecidos; etapa inválida; sala privada fora da lista; largar sem todos prontos; pronto; mexer nas pistas zera o pronto (e o host é sempre pronto); visitante não larga; regras fora dos limites; `started` com pilotos, regras e o JSON da pista (mesmo hash); com o campeonato andando ninguém entra nem troca de cor; `in` só ao host, com o id certo; `snap` só do host; `ev`; só o host encerra; o fim zera o pronto; host que sai no meio encerra e o visitante vira host; sala vazia some. Descobriu um erro real: a época começava em `0`, igual a "não pronto" (corrigido: começa em 1).
- **Steam de verdade** (uma conta, Spacewar): o transporte abre; o nome vem da conta; criar sala; as etapas ficam no lobby; o chat volta com o nome; a cor muda; largar sozinho é recusado; a lista enxerga a sala; torná-la privada; e uma mensagem direta para si mesmo **chegou** (a Steam aceita loopback entre contas iguais).
- **Convites** (mundo falso, 3 jogadores): só os amigos online aparecem; amigo offline não recebe; o host convida o Caio, que recebe o pedido e **entra sozinho** na sala certa (privada, sem estar pronto); quem já está na sala sai da lista; o botão da janela da Steam chama o overlay; com o campeonato andando o lobby não aceita mais ninguém. Na Steam de verdade a lista de amigos foi lida sem erro (26 online); **nenhum convite real foi enviado** nos testes.
- **Tela** (Play mode, Unity de host com o botão da Steam ligado e um visitante-robô no mundo falso, `SteamTransportTest.UiSetup`/`BotTick`): o nome fica "Hugo" e o campo desligado; a sala é criada; o robô entra e fica pronto; ao mexer nas etapas o pronto dele zera e ele confirma de novo; o host larga; a corrida roda (755 snapshots entregues ao robô) e o carrinho do robô anda com o botão dele; a tela é a do campeonato offline, com o chat. Na sala, a lista **Amigos online** mostrou o robô, o clique em **Convidar** (evento de teclado/gamepad do UI Toolkit) fez o robô entrar e ficar pronto, e ele saiu da lista.

Regressão: `OnlineSmokeTest` (servidor Node, 42 verificações) e `SteamSpacewarTest` (24) continuam passando.

### 24.5b steam_appid.txt nas builds (Windows e macOS)

A Steam procura `steam_appid.txt` **ao lado do executável**. `SteamBuildPostprocessor` copia o arquivo da raiz do projeto (`480` = Spacewar) depois de cada build:

- **Windows e Linux:** para a pasta da build, ao lado do `.exe`.
- **macOS:** o executável fica **dentro do pacote**. Antes o arquivo ia só para a pasta que contém o `Autorama.app`, onde a Steam não o via ("sem AppId" no Mac). Agora vai para `Autorama.app/Contents/MacOS/` **e** para o lado do `.app`.
- Só vale para o teste com o Spacewar. Numa build enviada à Steam (SteamPipe) com o AppId próprio, a Steam informa o app ao abrir o jogo e o arquivo não é necessário (convém não enviá-lo).
- Não foi possível gerar uma build de macOS nesta máquina (Windows): a correção está conferida só pela leitura do código e pela compilação.

### 24.6 O que falta

1. **Duas contas de verdade:** nada disso provou ainda a chegada entre dois jogadores em máquinas diferentes (ver o roteiro em 24.3). A mensagem direta para si mesmo chegou, o que é um bom sinal, mas não é a rede.
2. **Tamanho do snapshot** (~1,2 KB): na rede real a Steam fragmenta mensagens grandes sem confiabilidade e perde a mensagem toda se um pedaço se perder. Se houver perda visível, reduzir o snapshot ou mandá-lo confiável.
3. **Rich Presence** (mostrar "numa sala do Autorama" para os amigos, com o botão "Entrar no jogo") e testar o convite de verdade entre duas contas, incluindo o jogo fechado (`+connect_lobby`).
4. **AppId próprio** e a taxa da Steam Direct (US$ 100) antes de publicar; o 480 serve só para teste. Num app seu, o transporte já filtra por `autorama=1` e pela versão do protocolo.

## 25. Pista de 4 carros

Uma pista nasce de **2 ou de 4 carros** e fica nesse tipo. Construtor, corrida livre, campeonato e online suportam os dois tipos, e numa pista de 4 podem correr **2, 3 ou 4 carros** (seção 27).

### 25.1 A ideia: mesma geometria em células, escala 2 no mundo

Em vez de criar um segundo catálogo de peças, a pista de 4 usa **as mesmas peças e os mesmos ids** (`reta-curta`, `curva-longa-inclinada`…) e a mesma conta em células. O que muda é quanto vale uma célula:

| | Pista de 2 | Pista de 4 |
|---|---|---|
| 1 célula no mundo (`TrackMath.Scale`) | 1 | **2** |
| Trilhos, em células (`TrackMath.LanesOf`) | ±0,25 | **±0,125 e ±0,375** |
| Trilhos, no mundo | ±0,25 | ±0,25 e ±0,75 |
| Raio da curva no centro, no mundo | 2,5 | **5** |
| Raio do trilho de dentro / de fora (mundo) | 2,25 / 2,75 | **4,25 / 5,75** |
| Carrinho (mundo) | 0,60 × 0,32 | o mesmo |

Por isso o construtor inteiro (encaixe, sobreposição, mesa que cresce, fechar circuito com Q, frente/trás da largada) funciona sem mudar nada: tudo é em células. Quem mostra é que multiplica:

- `TrackBuilder.Faixas` (2 ou 4), `Scale`, `CellToWorld`/`WorldToCell`. A raiz das peças geradas ganha `localScale = Scale`; a mesa (`GridBoard.Build(size, scale, mesa4)`) também.
- O mouse vira célula com `WorldToCell` (célula sob o mouse, arrastar a largada). O enquadramento, as réguas e a barra de escala usam `CellToWorld`. `Shifted` (a mesa cresceu e a pista foi empurrada) já sai em unidades do mundo.
- No resumo, `cm por célula = escalaCm × Scale` (a célula da pista de 4 tem o dobro da largura).

A física fica **no mundo**: `LanePath(segs, offset, scale)` multiplica posições e alturas por `scale` e divide a curvatura (`k = dir / ((R − dir·off) · scale)`). A rampa continua em níveis por célula (o ângulo é igual nas duas pistas). O grid e a bandeirada também escalam (`GridPos = GridS × Scale`, marca em `LineS × Scale`), assim como a altura de quem sai da pista e o recuo ao recolocar (0,4 × Scale). A física é a da pista de 2 esticada (seção 25.5b): a velocidade, o freio, a rampa e a aderência são multiplicados pela escala no `RaceSim`; `ACCEL`, `BRAKE`, `SLIP_GAIN` e `SLIP_DECAY` não mudam.

```csharp
public static readonly float[] Lanes4 = { -0.375f, -0.125f, 0.125f, 0.375f };
public static float[] LanesOf(int faixas) => faixas == 4 ? Lanes4 : Lanes;
public static float Scale(int faixas) => faixas == 4 ? 2f : 1f;
```

**Cruzamento:** cada trilho faz o S `l·cos(π·t)`, então troca com o espelho: **1↔4 e 2↔3**. O S do 1 e do 4 é maior (comprimento com a amplitude de cada trilho: `CrossLaneLength(length, |offset|)`). Com cruzamentos em número ímpar, `Analyze` faz a média de cada par espelhado.

### 25.2 JSON e identidade

- Campo novo `"faixas": 4` no JSON da pista. Sem o campo (todas as pistas antigas e as do HTML) é **2**; qualquer valor diferente de 4 vira 2 (`TrackMath.Faixas`).
- Identidade para os recordes: a pista de 4 começa a cadeia com `f4|` antes do FNV-1a (`"f4|largada:0:0|…"`). As de 2 **não mudam**: oval = `a34f4cb9`, 8 com ponte = `81546106`. A mesma forma em 2 e em 4 são pistas diferentes, com recordes separados.

### 25.3 Construtor

- Seção **TIPO DA PISTA** no painel: **2 carros · 4 carros**. Com só a largada, troca na hora (`SetFaixas`, entra no desfazer). Com peças, o segundo clique começa uma **pista nova** do outro tipo (`NewTrack(faixas)`; Ctrl+Z volta).
- **Nova pista** mantém o tipo atual; os exemplos (oval, 8) abrem no tipo atual. Título do painel: `AUTORAMA · 4 TRILHOS`.
- A biblioteca mostra o tipo na linha de cada pista (`4 carros · 12 peças · …`).
- Resumo com os 4 trilhos (cores vermelho, azul, verde e amarelo: `--trilho-a…d` no USS) e "mais longo: trilho 4 +X cm (sobre o 1)".

### 25.4 Arte própria (não é a de 2 esticada)

Tudo gerado por `ferramentas/gen-texturas.js` (bloco "PISTA DE 4 CARROS") e ligado pelo menu **Autorama > Atualizar materiais e ícones** (campos `*4` do `TrackTheme`). Estilo "circuito":

- **Asfalto** azulado e mais liso (`#2A3138`, ruído mais fino), **trilhos de cobre trançado** (listras diagonais) em vez de aço, **tracejado branco** no meio (entre os trilhos 2 e 3), acostamento cinza-azulado nas bordas e uma tinta bem leve da cor de cada trilho em volta da fenda.
- **Curva plana:** zebra **azul e branca**, 6 listras por célula. **Inclinada:** chevrons brancos subindo para o lado alto, o asfalto clareando em azul e um **muro azul** na borda de fora.
- **Cruzamento:** as 4 fendas em S e um **losango branco** no meio.
- **Largada** (`pista4-largada.png`, a peça inteira numa imagem, 1024 × 2048): um **box em U na cor de cada trilho** em volta do lugar do carrinho, o **número do trilho** (dígitos de 7 segmentos) atrás do box e a bandeirada quadriculada larga. Por isso `TrackPieceView` usa v de 0 a 1 na largada de 4 (como no cruzamento) e não desenha a faixa de bandeirada separada.
- **Peças no alto:** muro azul listrado (`mureta4.png`) mais fino e mais alto (0,02 × 0,06 célula) e, embaixo, **três pilares quadrados de aço escuro** por fileira (bordas e meio) com uma **travessa** de borda a borda, a cada 1 célula (`BuildPillars4`). A travessa vai de `SurfaceY(−0,475)` a `SurfaceY(+0,475)`, 0,035 abaixo da pista, inclinada junto com a curva inclinada (antes era reta na altura do meio e furava a pista do lado de dentro).
- **Mesa** em tom frio (`grade-mesa4.png`) e **ícones** próprios (`icone4-*.png`: 4 trilhos coloridos; o painel troca os ícones da paleta pelo tipo).
- **Carrinhos 3 e 4:** `carrinho-verde.png` e `carrinho-amarelo.png` (o mesmo molde), em `TrackTheme.cars34`. Sem o tema atualizado, a corrida repete o vermelho/azul.
- Texturas `pista4-*` importam até 2048 px (o dobro de detalhe por célula).

### 25.5 Corrida

- `RaceSim.SetTrack(segs, closed, faixas)`: `cars` passa a ter 2 ou 4 (`sim.N`); `paths`/`aiSkill` têm 4 lugares (`MaxCars`). Tudo que era "os dois" virou laço até `N`: passo, IA, fim da prova (acaba quando **todos** chegam ou no limite do campeonato) e `HumanBest`.
- **Colisão por pares:** 1 par na pista de 2, 6 na de 4 (`CollidePair`, com o "já estava encostado" guardado por par em `pairContact`). A conta de cada par é a mesma de antes.
- **Teclas:** os humanos ganham os conjuntos **na ordem dos trilhos**: o 1º humano usa as teclas do **jogador 1** (padrão A · S, S = meia), o 2º as do jogador 2, o 3º as do 3 e o 4º as do 4 (seção 36). Com um humano só ele usa o conjunto 1 em qualquer trilho (a regra antiga é o caso particular). Os controles seguem a mesma ordem (1º controle, 2º…).
- **Corrida livre na pista de 4:** "Jogador 2 é um robô" continua; aparece **"Jogadores 3 e 4 são robôs"** (`RaceSettings.bot34`, ligado por padrão), com a mesma qualidade.
- Tela: 4 painéis de jogador mais baixos (`.pads--4`), 4 fichas no placar com a posição de cada um (`Order()`: chegada, voltas e depois a **fração da volta**, porque os trilhos têm comprimentos diferentes), resultado com as 4 posições, câmera **Atrás do carro** com Jogador 1 a 4 e a **Dinâmica** enquadrando o retângulo dos 4 (`SetRaceTargets(pos[], heading[], count, focus)`).
- Exemplos novos na lista de pistas: **oval de 4 carros** e **8 com ponte de 4 carros** (`TrackSave.Four`).

### 25.5b Física igual em 2, 4 e 6 (`RaceSim`, `S` = Scale)

Antes, as constantes ficavam fixas no mundo: a curva da pista de 6 tinha raio 3× maior, então a derrapagem quase não acontecia e dava para acelerar tudo nela, enquanto na de 2 o carrinho saía da pista em 0,1 s. Agora a física é a da pista de 2 esticada por `S`:

| Conta no passo (`Step`, `AiDrive`) | Antes | Agora |
|---|---|---|
| Velocidade máxima (`top`) | `vmax` | `vmax × S` |
| Freio fixo (`Brake0`) | `0,5` | `0,5 × S` |
| Rampa (`SlopeG`) | `8 × slope` | `8 × S × slope` |
| Aderência na razão `v²·k / grip` | `grip` | `grip × S` |
| IA: freio de olhar à frente (`AiBrake`) | `20 × d` | `20 × S × d` (a janela `AiLook` também × S) |
| IA: limite de curva | `√(grip·q.grip/|k|)` | `√(grip·S·q.grip/|k|)` |
| `ACCEL`, `BRAKE`, `SLIP_GAIN`, `SLIP_DECAY` | — | não mudam |

Por que vale: com `v`, comprimento e raio multiplicados por `S`, a razão `v²·k/grip` só fica igual se `grip` também for × `S`. O tempo é o mesmo nas três pistas, então a derrapagem e a IA ficam como antes. A correção da IA da seção 25.5 (dividir a coragem por `S`) saiu, porque não é mais preciso.

`c.v`, `c.s` e `Travel` continuam em unidades do mundo. `vmax` continua em células por segundo: a velocidade em células por segundo é `v / S`, usada nas barras (`RaceController`, `RaceController.Audio`), no limite de curva da aba Corrida (`CornerLimit` já inclui `S`) e na estimativa de tempo do campeonato (`ChampData.EstimateMin`).

Testes (`script eval`, oval, `faixas` 2, 4 e 6, `vmax` 14, `grip` 29):

- Acelerador sempre no fundo, sem IA: nas três pistas todos os trilhos saem da pista uma vez na primeira curva, com velocidade máxima de 12,9 a 13,1 célula por segundo. Pela conta da física antiga, a de 6 não sairia (seção 25.5b, início).
- Robôs de qualidade 100 (todos os carros), 5 voltas, colisão e turbo ligados, `Random.InitState(7)`: 2 carros, 21,9 s · 4 carros, 22,3 s · 6 carros, 22,6 s; **nenhuma saída** em nenhuma pista.

Os tempos das seções 25.7 e 31.4 são da física antiga. Os recordes das pistas de 4 e de 6 vão mudar; as identidades (`f4|`, `f6|`) não.

### 25.5c Velocidade × √S (o carrinho não vira foguete)

Com a física × `S` (25.5b), o tempo de volta era igual em todas as pistas. Mas o carrinho não cresce: na pista de 8 ele andava 4 comprimentos de carro para cada 1 na de 2, e parecia um foguete. Agora a velocidade no mundo cresce com `RaceSim.Speed = √S` (×1,41 · ×1,73 · ×2), e as distâncias continuam × `S`. Para o carro se comportar igual em % da velocidade final, toda aceleração passa a ser × `G = Speed²/S` (que, com √S, vale 1):

| Conta | 25.5b | Agora |
|---|---|---|
| `top`, `Brake0`, `vr` da bolha, `JumpAi`, `LoopAi`, `JumpHard`, turbo da IA | × `S` | × `Speed` |
| `grip` (razão `v²·k/grip`, `CornerLimit`, `CurveV` da IA), `SlopeG`, `LoopG`, `JumpG`, `AiBrake`, `AiBrakePin` | × `S` | × `G` |
| distâncias (caminho, grid, `JumpBack`, `AiLook`, alturas) | × `S` | × `S` |

A volta demora √S vezes mais que na pista de 2. A barra de velocidade, o som, a dica de curva (`RaceController`) e o `ChampData.EstimateMin` dividem por `Speed`, não por `S`. A pista de 2 fica bit a bit igual.

Recordes: a identidade das pistas largas virou `f4v2|`, `f6v2|`, `f8v2|` (`Champ.TrackHash`). Os recordes e fantasmas feitos na velocidade antiga continuam nos arquivos, mas ficam para trás. A pista de 2 não muda (oval = `a34f4cb9`).

Teste (`script eval`, oval, `vmax` 14, `grip` 29, `ramp` 0,5, robôs de qualidade 100 em todos os trilhos, 5 voltas, colisão ligada, `Random.InitState(7)`): melhor volta de 4,58 s (2 trilhos), 6,10 s (4), 7,38 s (6) e 8,43 s (8); nenhuma saída. Velocidade máxima no mundo: 12,2 · 18,5 · 22,2 · 27,1.

### 25.6 Campeonato

- **Carros por bateria: 2 · 4** no Novo campeonato (`ChampDraft.faixas`, `Championship.faixas`). Só aparecem as pistas do tipo escolhido; trocar o tipo tira as etapas do outro (segundo clique). **Os dois tipos nunca se misturam.**
- Campeonato de 4 aceita **a partir de 2 pilotos**: os trilhos que sobram ficam vazios (seção 27).
- **Rodízio** (`MakeHeats(n, etapas, faixas)`): na bateria k correm os pilotos `k, k+1, k+2, k+3` (módulo n) nos trilhos 1 a 4. Cada piloto corre **uma vez em cada trilho** e a etapa tem n baterias, como na de 2. `Heat.p` tem 2 ou 4 posições; `Saved` confere `res.Length == p.Length`.
- Recordes por trilho: `lane3` e `lane4` em `TrackRecords` (vazios nas pistas de 2). Os de volta e de corrida continuam de gente só.
- Arquivo antigo (`campeonatos.json` sem `faixas`) abre como de 2.

### 25.7 Testes

`script eval` (sem cena), 4 robôs de qualidade 100, 5 voltas, passo 1/60 s, `Random.InitState(7)`:

| Pista | Hash | Trilhos (células) | Chegada (s) | Saídas |
|---|---|---|---|---|
| Oval, 2 | `a34f4cb9` | 37,133 · 33,991 | 21,933 · 20,883 | 0 · 0 |
| 8 com ponte, 2 | `81546106` | 57,562 · 57,562 | 27,166 · 27,166 | 0 · 0 |
| Oval, 4 | `6bcdca3d` | 37,918 · 36,347 · 34,777 · 33,206 | 35,383 · 33,966 · 32,783 · 32,316 | 2 · 0 · 0 · 0 |
| 8 com ponte, 4 | `961b213a` | 57,562 (os 4) | 41,483 (os 4) | 0 |

- A pista de 2 deu **exatamente os mesmos números** antes e depois da mudança (física, IA e colisão por pares).
- Caminho no mundo da oval de 4: 75,834 · 72,693 · 69,551 · 66,410 (o dobro das células).
- Rodízio de 5 pilotos em 4 trilhos: 5 baterias, cada piloto **uma vez em cada trilho**. Rodízio de 2 com 3 pilotos continua `[0,1] [1,2] [2,0]`.
- JSON sem `faixas` → 2; JSON de 4 ida e volta → 4.
- **IA na pista de 4:** no primeiro teste os robôs dos trilhos de fora saíam **9 vezes** cada no oval: a coragem (até 115% do limite) enchia a derrapagem nas curvas 2× mais longas. Correção: com `Scale > 1`, a parte acima do limite é dividida pela escala, `m = √(1 + (m² − 1) / Scale)` (os erros de propósito, m ≥ 1,45, ficam). Caiu para 2 saídas em 4 carros. Na pista de 2 nada muda.
- Tela (Play mode): construtor com o 8 de 4 (mesa com células de 2, réguas certas, arte nova, 4 carrinhos no grid) e corrida no oval de 4 com 4 fichas de posição e 4 painéis.

### 25.8 O que falta

Nada pendente.

## 26. Corrida por tempo (manches)

Segundo formato de prova, ao lado do **por voltas**. A corrida tem uma duração total e se divide em **uma manche por trilho**: 2 manches na pista de 2, 4 na de 4. No fim de cada manche os carrinhos param, cada um passa para o **trilho seguinte** (1→2, …, último→1) e uma nova contagem larga a manche. Uma prova de 1 min tem manches de 30 s na pista de 2 e de 15 s na de 4. Vence quem **andar mais**.

### 26.1 Regras

- **Distância** = bandeiradas + fração da volta: `Dist(k) = cross + LapFrac(s)`. Vale em trilhos de comprimentos diferentes (cada um mede a fração no próprio caminho). A ordem da prova usa a distância nos dois modos (por voltas, quem chegou vem antes).
- **Troca de trilho no mesmo ponto da volta:** o carrinho mantém a fração do caminho (`f = s / Total`) e vai para `f × Total` do trilho novo, parado. Quem estava fora da pista volta do ponto onde saiu. A contagem de bandeiradas continua (`crossBase = cross − (LineCount(s) − 1)` no caminho novo).
- A **volta que pegou a troca** (metade num trilho e metade no outro) conta na distância, mas **não vale como tempo** de volta (`lapDirty`): melhor volta e recordes só com voltas inteiras num trilho.
- O relógio de prova **para** durante a troca (`SwitchTime = 2,5 s`) e a nova contagem (`Count = 2,4 s`): `resumeT` guarda o tempo e a contagem usa `t` como antes. `RaceTime` e `TimeLeft` dão o relógio certo em qualquer fase.
- Por tempo não há chegada nem o limite de 30 s depois do primeiro (`cutoff`); a prova acaba no fim da última manche, e `winner` é quem tem a maior distância.
- Não há recorde por trilho nem recorde de corrida por tempo; o recorde de volta e o melhor pessoal continuam.

### 26.2 Código

- `RaceSettings.byTime`, `secs` (padrão 120; na aba Corrida de 1 a 10 min, de 30 em 30 s).
- `RaceSim`: fase nova `Switch`; `Manche`, `MancheLen = secs / N`, `EndManche()`, `RotateLanes()`, `PathOf(k)` (o caminho do trilho atual do carrinho k: `paths[cars[k].lane]`), `Dist(k)`, `TimeLeft`. `CarState.lane`, `crossBase`, `lapDirty`. Por voltas, `lane = k` sempre e tudo fica igual ao de antes.
- `LanePath.LapFrac(d)`: fração entre a última bandeirada e a próxima (com cruzamentos ímpares o caminho tem 2 marcas).
- `present[k]`: trilho vazio na bateria (campeonato por tempo com menos pilotos que trilhos). Carrinho ausente não anda, não colide, não aparece e não entra na ordem nem nas teclas (`KeySet` só conta os presentes).
- As teclas e os controles são **do piloto, não do trilho**: o carrinho k troca de trilho e continua com as mesmas teclas.

### 26.3 Tela

- Aba Corrida, em Ajustes: **Por voltas · Por tempo** e a duração ("2 min · 30 s por trilho").
- Relógio regressivo (o total antes da largada). Fichas: `2,24 v · T1` (distância e trilho atual). Painéis: "x voltas · trilho n" e, na troca, "Vai para o trilho n".
- Entre as manches: **TROCA DE TRILHO / manche 2 de 4** no meio da mesa (`.cd-text--switch`), e as luzes e o VAI! de novo em cada manche.
- Resultado e aviso de vitória com a distância ("13,65 voltas em 1 min").

### 26.4 Campeonato

- **Formato: Por voltas · Por tempo**, para o campeonato inteiro (`Championship.byTime`, `ChampDraft.byTime`). Cada etapa tem a duração (`Stage.secs`, 1 a 10 min) em vez das voltas.
- Por tempo, uma bateria já passa por todos os trilhos, então **cada piloto corre uma vez por etapa**. Com mais pilotos que trilhos, eles se dividem em **grupos equilibrados** na ordem do cadastro (`MakeHeats(n, etapas, faixas, byTime)`): 5 em 4 trilhos = `[0,1,2,−] [3,4,−,−]`; 6 em 2 = 3 grupos de 2; 3 em 2 = `[0,1] [2,−]`. Os trilhos que sobram ficam vazios (`−1`, mostrados como "trilho vazio").
- Mínimo de pilotos por tempo: 2, também na pista de 4 (o trilho vazio resolve).
- A etapa classifica todos os pilotos pela **distância** (`StageRow.dist`, gravada em `HeatResult.dist`); pontos e melhor volta como antes.
- Validação do arquivo: `heats.Count == HeatsPerStage(pilotos, faixas, byTime) × etapas`.

### 26.5 Online

- No lobby, seção **ETAPAS**, o host tem **FORMATO: Por voltas · Por tempo** (o mesmo ajuste `set.byTime` da aba Corrida, então largar usa o que está ali) e **PISTA: 2 carros · 4 carros** (`onlineFaixas`; a lista de pistas mostra só as do tipo escolhido, e trocar com etapas na lista pede um segundo clique e as tira). Todos leem a linha "**Por tempo · pistas de 4 carros** · com 3 jogadores, 1 trilho fica vazio em cada bateria".
- `start` leva `byTime`; cada etapa leva `secs`, `tempo` (o formato) e `faixas` (`NetStage`). O servidor Node e o transporte da Steam só validam `secs` (60 a 600) e repassam `tempo` e `faixas` no resumo da sala, que é de onde os visitantes leem o formato. Cliente antigo sem os campos: 120 s, por voltas, 2 carros.
- O servidor Node e o transporte da Steam validam `secs` entre 60 e 600 e repassam `byTime` no `started`.
- Snapshot: `mi` (manche) e `rt` (relógio guardado) na corrida; cada carro leva `lane`, `cb` (crossBase) e `ld` (lapDirty). O visitante só mantém a predição do próprio carrinho se ele estiver no mesmo trilho do host.
- Online continua só de 2 carros; por tempo com 3 pilotos, o grupo de 1 corre sozinho.

### 26.6 Testes

`script eval`, robôs de qualidade 90, 1 min, passo 1/60 s, `Random.InitState(7)`:

| Pista | Fins de manche (s) | Distância (voltas) | Trilhos de cada carro |
|---|---|---|---|
| Oval, 2 | 30 | 13,654 · 13,558 | 2 |
| 8 com ponte, 2 | 30 | 10,549 · 10,633 | 2 |
| Oval, 4 | 15 · 30 · 45 | 8,853 · 8,960 · 8,804 · 8,839 | 4 |
| 8 com ponte, 4 | 15 · 30 · 45 | 7,156 · 7,154 · 7,156 · 7,157 | 4 |

- O relógio de prova fecha em 60,000 s; com as pausas, o tempo real foi 67,4 s (pista de 2) e 77,3 s (pista de 4).
- Por voltas: os números da seção 25.7 continuam idênticos.
- Grupos: os cinco exemplos acima conferidos. Etapa por tempo com 3 pilotos em 2 trilhos: ordem pela distância (11,2 · 10,9 · 10,5), pontos 10+1 (melhor volta), 8, 6.
- `servidor`: `npm test` continua passando, com dois testes novos: `secs`, `tempo` e `faixas` chegam aos visitantes (sem os campos: 120, por voltas, 2), e duração de 30 s é recusada.
- Tela (Play mode, Editor em segundo plano, então a simulação foi avançada pelo script): oval de 4 por tempo na troca de trilho, com as fichas por distância, os painéis "Vai para o trilho n" e o aviso no meio.

### 26.7 O que falta

1. Teste do online por tempo com dois jogadores de verdade.

## 27. Trilho vazio: 2 ou 3 carros numa pista de 4

Numa pista de 4 podem correr menos carros. O trilho sem carro fica **vazio**: `RaceSim.present[k] = false` (o carrinho k não anda, não colide, não aparece, não entra na ordem nem nas teclas, e a prova por voltas acaba quando **os presentes** chegam).

- **Corrida livre:** na pista de 4 aparece **2 carros · 3 carros · 4 carros** (`RaceSettings.cars4`, padrão 4). Com 3, o trilho 4 fica vazio e o ajuste vira "Jogador 3 é um robô"; com 2, só os trilhos 1 e 2.
- **Campeonato por voltas:** `MakeHeats` faz `H = max(pilotos, trilhos)` baterias por etapa; na bateria k o trilho l recebe o piloto `(k + l) mod H`, ou fica vazio se esse número passa do total. Cada piloto corre **uma vez em cada trilho** e enfrenta os outros. 3 pilotos na pista de 4: `[0,1,2,−] [1,2,−,0] [2,−,0,1] [−,0,1,2]`. Com pilotos ≥ trilhos é o rodízio de sempre. Mínimo: 2 pilotos.
- **Campeonato por tempo:** já tinha os grupos com trilho vazio (seção 26.4).
- **Online:** a aba Online aceita pistas de 4; a primeira etapa decide o tipo e as outras precisam ser iguais (o host só vê as do mesmo tipo). No `started`, o cliente monta `faixas` pela primeira etapa e recusa etapas misturadas. Com 3 jogadores numa pista de 4, o rodízio acima. O servidor não muda (ele não conhece trilhos); o snapshot leva os 4 carros (o ausente também, parado).

### 27.1 Testes

- Rodízio por voltas: 3 pilotos em 4 trilhos = 4 baterias, 4 vazios, cada um 1× por trilho; 2 em 4 = 4 baterias, 8 vazios; 5 em 4 e 3 em 2 iguais ao de antes.
- Simulação, 3 robôs (qualidade 90) na oval de 4: por voltas acaba em 33,98 s com os 3 chegando (o 4º parado no grid); por tempo, 60 s, cada presente passou pelos 4 trilhos.
- Etapa de 3 pilotos na pista de 4: completa (4/4), 4 corridas cada, pontos 11 · 8 · 6.
- **Sincronia online** sem rede (`NetSync.Pack` → JSON → `Apply` a cada 3 quadros, como o host manda): 3 carros na oval de 4, por voltas e por tempo. O visitante termina na mesma fase, com o mesmo vencedor, a mesma distância (até a 3ª casa) e o mesmo trilho em cada carro. Snapshot de 4 carros: **1,8 a 2,0 KB** (o de 2 tinha ~1,25 KB).
- `OnlineSmokeTest` contra o servidor Node: as 42 verificações continuam passando; `npm test` também.
- Falta: dois jogadores de verdade numa pista de 4, e conferir na Steam real se o snapshot de ~2 KB (sem confiabilidade) chega bem (ver 24.6).

## 28. Jogo em 3D (branch `jogo-3d`, experimento)

Estilo **brinquedo low-poly**, pensando na Steam (sem a restrição do celular). A física não muda: o 3D é só a camada visual. A interface e as cores continuam as mesmas.

### 28.1 Pista com volume (`TrackPieceView`)

A malha continua gerada por código a partir da lista de peças, agora com corpo. Medidas no mundo (na pista de 4, a malha é em células e a raiz tem escala 2, então dividem por `TrackMath.Scale`):

- **Base** com espessura `Thickness = 0,09`: laterais, fundo (só nas peças no alto) e tampas nas pontas (`AddCaps`), no submesh 3 (`TrackTheme.side` / `side4`: plástico escuro; sem eles, o material dos pilares).
- **Fendas afundadas** `SlotDepth = 0,035`: o tampo é cortado em faixas entre as fendas; cada fenda tem duas paredes e um fundo. O `u` da textura continua sendo o deslocamento lateral (`o + 0,5`), então a pintura fica no lugar; paredes e fundo usam o `u` do meio da fenda (preto na textura). Meia largura da fenda: 0,022 (2 trilhos) e 0,011 célula (4 trilhos).
- **Cruzamento:** as fendas se cruzam, então o tampo fica liso (fenda só pintada).
- **Muro com corpo** (topo e face de dentro; a face de fora emenda na lateral da base): nas peças no alto, dos dois lados (0,10 de altura; 0,12 na pista de 4), e no **lado de fora das curvas inclinadas** (0,14).
- `AddBand(tri, s, ts, a, b, vScale, y)`: faixa entre duas bordas (`Edge`: deslocamento, altura sobre a superfície e `u`). Indo de `a` para `b` para a direita a face olha para cima; para baixo, olha para a direita; para cima, para a esquerda; para a esquerda, para baixo. Cada faixa tem os próprios vértices (quinas vivas).
- Como a base desce 0,09, o **tampo da mesa fica em y = −0,10** e os carrinhos continuam correndo no nível 0. Os pilares e a célula sob o mouse acompanham.

### 28.2 Mesa (`GridBoard`)

Tampo de madeira com moldura (0,7 além da grade, 0,5 de espessura), quatro pés e um chão claro 9 unidades abaixo, feitos com cubos e cópias do material da mesa sem a textura. Só são refeitos quando a mesa muda de tamanho.

Na corrida (`TrackBuilder.RaceMode` → `GridBoard.SetRacing`), a mesa encolhe em volta da pista: a caixa dela (`Info.bounds`) com 2 células de folga (`RaceMargin`), dentro da mesa do construtor, e a moldura, os pés e o tampo acompanham. A grade continua, mas apagada: cópia do material com emissão branca 0,35 (`Fade`), e o deslocamento da textura mantém as linhas nas mesmas células. Só a vista muda, o `boardSize` e a pista não mexem. Voltar ao construtor devolve a mesa inteira.

### 28.2a Grama na mesa da corrida

Na corrida, a mesa recortada ganha grama do pacote **Wind Grass Interaction** (Nyxis, em `Assets/Nyxis_GrassInteractionSystem`; usamos a malha `Grass_Patch.fbx`). O shader é uma cópia, `Assets/Autorama/Shaders/Grama.shader` (`Autorama/Grama`), que troca o jogador único do original por até 8 carrinhos (`_GramaCarros[8]`: xyz = posição, w = raio; `_GramaN`). O material é `Materiais/Grama.mat` (instancing; `_BladeHeight 0.5`, `_WindStrength 0.15`, `_WindSpeed 2`, `_PushStrength 0.12`, `_BendDownStrength 0.08`, `_Cutoff 0.45`, cores mais claras). `GridBoard.grassMesh`/`grassMaterial` ficam na cena.

- `View/GramaMesa.cs`: tufos em grade com sorteio fixo (semente 12345), espaçamento 0,12 no mundo (`Spacing`; cresce para ficar em até 60 000 tufos), tufo de 2,4 espaçamentos (± 25%), giro aleatório. Desenha com `Graphics.RenderMeshInstanced` em lotes de 1023, sem sombra projetada. A cada 0,5 s procura os `CarView`, e o raio do empurrão é 0,35 × escala.
- `TrackBuilder.Blocked()`: máscara de 1/8 de célula (`GrassRes 8`) onde a pista passa **no chão** (48 pontos por peça, `ZAt(t) ≤ 0,5`, raio `GrassClear` 0,54 célula: a meia largura e uma folga). Ali a grama não nasce. Embaixo das pontes ela nasce.
- **O tufo inteiro fora da pista** (`GramaMesa.Fill`): antes só o centro do tufo era testado, e as folhas de um tufo colado à pista (até 0,55 × escala do tufo) passavam por cima dela. Agora o tufo só nasce se o centro e 8 pontos a `TuftReach 0,6` × escala do tufo (4 eixos e 4 diagonais) estão fora da máscara. Visto no Play: oval de 6 trilhos (perseguição e de cima) e a Mizuka (de cima e inclinada, com a curva inclinada), sem folha sobre a pista.
- Com a grama, o tampo da corrida fica verde (`#739E4D`) com a grade apagada por cima.
- Teste: no Play, com a mesa no modo corrida, a grama cobre a mesa e some embaixo da pista.

### 28.3 Carrinho 3D (`CarView`)

- As três bolhas (Padrão, Asa e Lisa) e o encaixe de modelo importado estão na seção 46. O que segue é a bolha Padrão.
- Montado com cubos e cilindros: assoalho, capô, traseira, cabine escura, teto, faixa e bico na segunda cor, aerofólio sobre dois apoios e quatro rodas. Mesma caixa da física (0,60 × 0,32), frente em +X, chão em y = 0.
- **Duas cores:** a principal é a do trilho ou a do piloto (`SetColors`); a segunda é branca, ou escura quando a principal é clara. Substitui a pintura `CarTexture` do carrinho chapado.
- **Movimento:** rodas giram com a velocidade; o carrinho inclina na rampa (pitch), **deita na curva inclinada** (`RaceSim.CarBank`, de `LanePoint.bank`: o ângulo lateral da superfície) e **capota** ao sair da pista. A derrapagem (traseira saindo) já vinha da pose da física.
- Modelo escolhido para substituir o provisório: https://poly.pizza/m/EMcTJiXibv. O site é bloqueado no navegador do assistente: o arquivo (GLB ou FBX) precisa ser baixado à mão e colocado em `Assets/Autorama/Modelos/`.

### 28.4 Teste

Play mode, 8 com ponte, câmera perto do carrinho azul (`docs/previa-3d.png`): fendas afundadas, curva inclinada com muro, ponte com pilares, mesa com moldura e os dois carrinhos com volume e sombra. Corrida rodando normalmente (a física é a mesma).

### 28.5 Zebra em relevo e pórtico de largada

- **Zebra em relevo** no lado de fora das curvas planas, onde a textura já pinta a zebra: sobe em chanfro (0,012 de largura), fica plana a 0,022 de altura e desce na borda. Vai de 0,40 a 0,48 do centro (0,43 a 0,475 na pista de 4). Nas peças no alto o muro ocupa o lugar.
- **Pórtico** sobre a bandeirada (`BuildGantry`, na peça de largada): dois postes fora da pista (0,09 além da borda), travessa quadriculada a 0,95 de altura e um **semáforo de três luzes**. `TrackPieceView.SetStartLights(vermelhas, verde)` acende as luzes (cor e emissão) junto com as da tela: 1, 2, 3 vermelhas na contagem e as três verdes no primeiro segundo de cada largada ou manche.
- Teste (Play mode, construtor, oval): `docs/previa-3d-largada.png` (2 carros) e `docs/previa-3d-pista4.png` (4 carros). Zebra com volume nas curvas, pórtico com as três luzes, carrinhos no grid, seta de encaixe e célula sob o mouse no lugar. A pista de 4 usa o mesmo código, com as medidas divididas pela escala.

### 28.6 Próximos passos

1. Trocar o carrinho provisório pelo modelo.
2. Sala em volta da mesa (ProBuilder), luz mais quente e pós-processamento leve.
3. Ajustar as câmeras 3D e "Atrás do carro" para o novo visual (não foram vistas em movimento: o Editor estava em segundo plano).

## 29. Som (branch `jogo-3d`)

Todos os sons são **sintetizados em tempo de execução** (`RaceController.Audio.cs`), sem arquivos de áudio: `AudioClip.Create` + `SetData`, 44,1 kHz, mono. A cena não tinha `AudioListener`; `AudioStart` põe um na câmera.

| Som | Como é feito | Quando toca |
|---|---|---|
| **Motor** (um por carrinho, em laço) | Silvo agudo tipo broca de dentista: 1400 e 1409 Hz batendo entre si, mais 2800, 4200 e 5609 Hz e um chiado de ar leve; sem grave (a 1ª versão era um zumbido de 90 Hz, que não agradou) | Volume `(0,25 + 0,75·T) × min(1, 6·v/vmax + T)`; **tom** `0,55 + 1,9 · √(v/vmax)` (× 1,03 por trilho): de ~770 Hz parado a ~3,4 kHz no fundo. 0,15 por carro (0,10 na pista de 4) |
| **Pneu** (um por carrinho, em laço) | Ruído num ressonador de dois polos em 2,2 kHz, pontas cruzadas | Quando a derrapagem passa de 25%: volume `((slip − 0,25)/0,75)² × 0,5` |
| Bipe | 520 Hz, 0,2 s | A cada luz vermelha da contagem (também nas manches) |
| Largada | 1040 Hz + oitava, 0,55 s | Luz verde |
| Batida | Ruído + grave descendo, 0,22 s | `sim.Spark` (primeiro toque de cada par) |
| Saída de pista | Três estalos de "plástico quicando", 0,6 s | Quando `offs` de um carrinho sobe |
| Volta | Dois tons (880 → 1320 Hz), 0,35 s | `sim.LapDone` (mais baixo para os robôs) |
| Troca de trilho | 660 → 440 Hz, 0,5 s | Entrada na fase `Switch` (corrida por tempo) |
| Vitória | Dó, mi, sol, dó, 1,1 s | Quando `winner` aparece |

- **Volume:** `RaceSettings.volume` (0 a 100, padrão 70), controle "Som" nos Ajustes da aba Corrida. Fora das abas de corrida fica tudo mudo.
- `AudioTick` roda em todo `Update` (corrida livre, campeonato e online).
- Os laços ficam sempre tocando, com volume 0 quando não há o que ouvir; se a Unity parar algum, `AudioTick` religa.

### 29.0 Opções de motor

O timbre do motor não agradou nas duas primeiras versões (zumbido grave, depois o silvo de broca) e não dá para o assistente ouvir. Por isso o motor virou uma **escolha**: nos Ajustes da aba Corrida, o botão **Som do motor: … ▸** alterna as opções, inclusive no meio da corrida (`RaceSettings.motorSound`, `NextMotor`, `MotorSound { clip, p0, p1, vol }`; tom = `Lerp(p0, p1, √(v/vmax))`).

| Opção | Receita | Tom (parado → fundo) |
|---|---|---|
| Broca | 1400 + 1409 Hz batendo, 2800, 4200, 5609 Hz e chiado leve | 0,55 → 2,45 |
| Elétrico suave | 420 Hz quase puro, com um pouco de 840 e 1260 Hz | 0,6 → 2,6 |
| Escovas | Dente de serra de 170 Hz (9 harmônicos) modulado em 340 Hz, com "areia" | 0,6 → 2,4 |
| **Turbina** (padrão, a escolhida; volume 0,4, quase metade do primeiro ajuste) | Chiado de ar forte com silvo de 2100 + 2112 Hz | 0,6 → 2,0 |
| Ronco | Dente de serra de 70 Hz (6 harmônicos) com 35 Hz | 0,7 → 2,8 |
| Seu arquivo | `persistentDataPath/autorama/sons/motor.wav` (PCM 16 bits, mono ou estéreo), lido por `LoadWav`; só aparece se o arquivo existir | 0,6 → 2,0 |

Para a gravação: um trecho curto (1 a 3 s) de motor em rotação constante, que emende bem em laço.

Teste: as 5 opções carregam, alternam em sequência e ficam tocando (pico entre 0,62 e 0,89). O `motor.wav` não foi testado (não havia arquivo).

### 29.1 Teste

Play mode, `script eval` (os números, não o ouvido: **ninguém ouviu ainda**):

- 1 `AudioListener`; os 9 clipes existem com as durações da tabela, pico entre 0,34 e 1,00, e todos começam e terminam em 0 (sem estalo). O primeiro teste achou o som de saída de pista começando em −0,40 e a vitória terminando em 0,08: corrigidos com um ataque de 3 ms e uma queda de 50 ms.
- Corrida no oval com dois robôs (qualidade 90 e 30): motor do carro 1 com volume máximo 0,168 e tom de 0,70 a 2,74; pneu com volume máximo 0,288; 1 saída de pista; efeitos tocando no fim (vitória). No grid: motor e pneu em 0.
- Os laços não estavam tocando no primeiro teste (`isPlaying` falso); com o religar no `AudioTick`, motor e pneu aparecem tocando.

### 29.2 O que falta

1. **Ouvir e ajustar o timbre** (principalmente o motor e o pneu).
2. Som nos menus e no construtor (clique, encaixe de peça), música.

### 29.3 Som posicionado e Doppler

Motor, pneu e turbo de cada carrinho saem **de onde ele está** (as três fontes vão para `cars[k].position` a cada quadro), e quem ouve é a câmera principal (o `AudioListener` dela). Assim o carro do outro lado da mesa fica baixo, e o som vem do lado em que ele está.

- **Volume pela distância** (nosso, não o da Unity): `ganho = max(SoundFloor, (dPerto + ref) / (d + ref))`, com `ref = SoundRef × escala` e `dPerto` = a distância do carro mais perto da câmera. O carro mais perto toca cheio. Assim a vista de cima (todos longe e à mesma distância) não fica muda, e a perseguição e a TV destacam quem está perto. As fontes usam `rolloffMode = Custom` com curva constante 1: a Unity só faz o lado (`spatialBlend = SoundPan`).
- **Doppler à mão** (`dopplerLevel = 0` na Unity): `vr` = quanto a distância à câmera muda por segundo, suavizada com `1 − e^(−DopplerRate·dt)`. O tom fica × `c / (c + vr)`, entre `DopplerMin` e `DopplerMax`, com `c = DopplerC × vmax × Speed`. Com os 343 m/s da Unity o efeito sumia na escala da mesa, e o Doppler da Unity pulava a cada corte de câmera. Aqui, um salto mais rápido que 3× a velocidade máxima conta como corte e mantém o `vr` anterior. Na perseguição, o seu carro anda junto com a câmera: `vr ≈ 0` e o tom fica igual. Os outros carros dão o "nhéééuuum" quando passam.
- **Efeitos de um carro só** (saída de pista, batida em `sim.Spark`, ligar o turbo, tanque enchendo) tocam × o mesmo ganho, sem o lado. Bipes, largada, volta e vitória continuam 2D.
- **Tela dividida** (`SplitOn`): a Unity só aceita um `AudioListener`, então tudo volta a ser 2D, com ganho 1 e sem Doppler. Fora da corrida e na pausa, também.

| Constante | Valor |
|---|---|
| `SoundRef` | 4 células (× `sim.Scale`) |
| `SoundFloor` | 0,15 |
| `SoundPan` | 0,75 |
| `DopplerC` | 6 (× velocidade máxima) |
| `DopplerRate` | 8 /s |
| `DopplerMin`, `DopplerMax` | 0,8 e 1,25 |

Teste (por `script eval`, com as fórmulas e vmax 14, escala 1). Doppler: × 1,200 com o carro vindo na velocidade máxima e × 0,857 indo. Ganho com o mais perto a 3 de distância: 1,00 a 3, 0,50 a 10 e 0,29 a 20. Na escala 4, mais perto a 12 e outro a 80: 0,29. Compila sem erro. **Ainda não foi ouvido numa corrida.**

## 30. Sugerir pistas ao host (online)

No lobby, qualquer visitante pode **sugerir uma das próprias pistas** ao host; o host decide. Vale no servidor Node e na Steam, com as mesmas regras.

### 30.1 Fluxo

- **Visitante** (seção "SUGERIR UMA PISTA AO HOST", em ETAPAS): lista as pistas dele que são **circuitos fechados**; se o host já escolheu o tipo (2 ou 4 carros), só as desse tipo. Clicar manda a pista e marca "enviada ✓" (cada pista só uma vez por sala).
- **Host** (seção "SUGESTÕES DOS PILOTOS"): cada sugestão mostra miniatura, nome, "de Fulano" e três botões: **Incluir** (vira etapa, com a mesma regra de tipo de qualquer etapa: se for de 4 e o campeonato é de 2, recusa e a sugestão fica), **Salvar** (guarda na biblioteca do host, sem sobrescrever: se já há uma pista com o nome, grava "Nome (de Fulano)") e **Ignorar**. Também aparece um aviso: "Beto sugeriu a pista “…”".
- As sugestões existem só no lobby, na memória do host; saem ao largar, ao sair da sala ou ao entrar numa sala.

### 30.2 Mensagens

- Visitante → host: `{t:"suggest", track, hash, faixas, json}` (`NetOut`). O servidor (ou a Steam) repassa só ao **host**, como `{t:"suggested", from, name, color, track, hash, faixas, json}` (`NetMsg`). O remetente (`from`, `name`, `color`) vem do servidor ou da Steam, **nunca do texto**.
- Servidor Node (`suggest`): só no lobby; o host não sugere para si; `hash` com 8 hexadecimais; `json` até 100 KB; **3 sugestões por minuto** por jogador; `faixas` diferente de 4 vira 2; o nome é limpo (`clean`, 60 caracteres).
- Steam (`Suggest` no visitante, `case "suggested"` no host): as mesmas regras, refeitas **dos dois lados** (o host não confia no visitante); mensagem direta confiável ao dono do lobby.

### 30.3 O que o host confere (`OnSuggested`)

Nada que veio da rede é confiado: o JSON é lido, a pista precisa ser **um circuito fechado**, `Champ.TrackHash` tem que **bater** com o `hash` dito, e valem os limites **12 sugestões no total**, **3 por jogador**, sem repetir a mesma pista do mesmo jogador e sem sugerir o que já é etapa. JSON inválido é ignorado em silêncio. O nome vem com `Safe` (sem rich text).

### 30.4 Testes

- `servidor`: `npm test` ganhou 6 verificações (chega ao host com quem mandou e o nome limpo; não volta ao visitante; host não sugere para si; identidade inválida; grande demais; tipo desconhecido vira 2; 3 por minuto).
- `SteamTransportTest` (mundo falso, 3 jogadores): as mesmas 7 verificações, passando; a parte da Steam de verdade falhou no "criar sala" (esta máquina), como antes de mudar o código.
- Play mode, host simulado (`OnSuggested`, `AcceptSuggestion`, `SaveSuggestion`): sugestão válida entra; repetida, de identidade errada, pista aberta e lixo no lugar do JSON são recusadas; 4 formas diferentes do mesmo jogador ficam em 3, e a mesma forma de outro jogador entra; a lista do host desenha uma linha por sugestão; incluir pista de 4 num campeonato de 2 é recusado e, depois de escolher 4 carros, entra como etapa e sai da lista; salvar grava na biblioteca (o arquivo de teste foi apagado).
- **Não testado:** a tela com dois jogadores reais, e a Steam de verdade.

## 31. Pista de 6 carros

Terceiro tipo de pista, na mesma ideia da de 4 (seção 25): **mesmas peças e ids**, a geometria em células igual e a célula valendo mais no mundo. Existe só na Unity. Numa pista de 6 correm de 2 a 6 carros (trilho vazio, seção 27).

### 31.1 Medidas

| | 2 | 4 | **6** |
|---|---|---|---|
| 1 célula no mundo (`TrackMath.Scale`) | 1 | 2 | **3** |
| Trilhos, em células (`LanesOf`) | ±0,25 | ±0,125 · ±0,375 | **±1/12 · ±1/4 · ±5/12** |
| Trilhos, no mundo | ±0,25 | ±0,25 · ±0,75 | **±0,25 · ±0,75 · ±1,25** |
| Raio no centro, no mundo | 2,5 | 5 | **7,5** |
| Raio do trilho de dentro / de fora | 2,25 / 2,75 | 4,25 / 5,75 | **6,25 / 8,75** |

O espaço entre trilhos é sempre **0,5 no mundo**. `TrackMath.Faixas(f)` aceita 2, 4 e 6 (qualquer outro valor vira 2). No JSON: `"faixas": 6`. A identidade da pista para os recordes começa com `f6|` (oval de 6 = `265259f3`, 8 com ponte de 6 = `27ae435c`; as de 2 e de 4 não mudaram). O cruzamento troca os trilhos em espelho: 1↔6, 2↔5, 3↔4 (`Analyze` faz a média de cada par com cruzamentos ímpares).

`RaceSim.MaxCars = 6` (`present`, `aiSkill`, `paths`, `pairContact`: 15 pares de colisão). A física é a da seção 25.5b (escala 3).

### 31.2 Arte (`ferramentas/gen-texturas.js`, bloco "PISTA DE 6 CARROS")

Mesma família da de 4 (asfalto azulado, trilhos de cobre, tracejado no meio entre o 3 e o 4, zebra azul e branca, chevrons nas inclinadas, losango no cruzamento), com as larguras em células multiplicadas por `R6 = 2/3` para os detalhes terem o mesmo tamanho no mundo. Largada com **6 boxes numerados de 1 a 6** (dígitos 5 e 6 novos). Texturas `pista6-*` (importam a 2048 px), ícones `icone6-*` e carrinhos **roxo** (`#8B3FD9`, trilho 5) e **ciano** (`#19B5C9`, trilho 6). A mureta e a mesa usam a imagem da de 4 (outros materiais). `TrackTheme.art6` (`WideArt`) guarda as superfícies, e `HasWide`, `Guard`, `Support` e `Board` escolhem por tipo.

### 31.3 Construtor, corrida e campeonato

- **Construtor:** botão **6 carros** em TIPO DA PISTA; título "AUTORAMA · 6 TRILHOS"; exemplos "oval de 6 carros" e "8 com ponte de 6 carros"; ícones `icone6-` (com `icone4-` e `icone-` como reserva). A câmera aceita pistas maiores (`maxSize` 80, distância 3D até 300).
- **Corrida livre:** "2 · 3 · 4 · 5 · 6 carros" (os que cabem na pista; `RaceSettings.cars4` passou a padrão 6 e é limitado ao número de trilhos); "Jogadores 3 a N são robôs".
- **Teclado só até 4 humanos** (A·S, L·K, ↑·↓, 8·5 do numérico). O **5º e o 6º humano jogam só de controle**: o painel mostra "ACELERAR · controle", ou "PRECISA DE UM CONTROLE" se não houver. Quem não tem controle, fica de robô (padrão). No campeonato a bateria mostra "só com controle".
- **Seis painéis de jogador** e seis fichas de posição, compactos (`.pads--6`, `.hud--6`: sem a legenda dos medidores e sem a melhor volta).
- **Campeonato:** "6 carros" no tipo; rodízio de `max(pilotos, 6)` baterias por voltas; por tempo, grupos de até 6; recordes por trilho 5 e 6 (`lane5`, `lane6`); o aviso de trilhos vazios vale para 4 e 6. **Online:** botão "6 carros" no lobby, `faixas` 6 no servidor e na Steam (sem o campo: 2).

### 31.4 Testes

`script eval`, robôs de qualidade 100, 4 voltas (por tempo, 120 s), `Random.InitState(7)`:

| Pista | Trilhos (células) | Resultado |
|---|---|---|
| Oval, 6 | 38,180 · 37,133 · 36,086 · 35,038 · 33,991 · 32,944 | por voltas 33,1 · 32,2 · 31,3 · 30,4 · 29,5 · 28,6 s, 0 saídas; por tempo: cada carro passa pelos 6 trilhos, distâncias 15,548 a 15,554 |
| 8 com ponte, 6 | 57,562 (os 6) | por voltas 49,749 s para os 6; por tempo 9,582 a 9,584 voltas |

- Rodízio por voltas: 5 pilotos em 6 trilhos = 6 baterias; 3 em 6 = 6; 8 em 6 = 8; cada piloto corre **1× em cada trilho**. Por tempo: 5 → 1 grupo, 8 → 2 grupos de 4.
- JSON de 6 ida e volta = 6; `faixas: 5` = 2. Hashes de 2 e de 4 iguais aos de antes.
- Servidor: `npm test` com 2 verificações novas (tipo 6 chega aos visitantes e na sugestão; 5 vira 2).

### 31.5 Merge com a branch `jogo-3d`

A `pista-6-carros` nasceu da `main` (2D) e depois recebeu o 3D (`jogo-3d`). Conflitos resolvidos: `RaceSim.cs` (as duas linhas de ajustes), `TemaPista.asset` (fica o da 6; o menu Atualizar materiais refaz os campos do 3D) e `TrackPieceView.cs` (partiu da versão 3D com as mudanças de 6 trilhos por cima: fenda `0,022 / k`, zebra e muro em células próprias para 6, pilares e pórtico por tipo de pista).

### 31.6 O que falta

Conferir na tela a pista de 6 em 3D (construtor e corrida com 6 carros), os 6 painéis e as fichas, e jogar de verdade com 5 e 6 humanos (controles).

## 32. Adaptar a pista para 2, 4 ou 6 carros

Como as pistas de 2, 4 e 6 usam as **mesmas peças e a mesma forma em células** (seções 25 e 31), a pista aberta no construtor pode ser **adaptada** de um tipo para outro **sem perder nada**: só mudam a largura da pista, o número de trilhos e a escala no mundo.

- Os botões **2 carros · 4 carros · 6 carros** (TIPO DA PISTA) agora **adaptam a pista aberta**. Antes, com peças na mesa, eles começavam uma pista nova. Para uma pista vazia nova continua o botão **Nova pista** (ela mantém o tipo atual).
- `TrackBuilder.AdaptTo(faixas)`: troca `Faixas` e o nome dentro de um `Commit`, então **Ctrl+Z desfaz** (o instantâneo do desfazer já guarda `faixas` e o nome). A mesa e as peças são refeitas na escala nova e o painel enquadra a pista de novo.
- **O nome ganha o tipo:** "Oval" vira "Oval (6 carros)", e "Oval (6 carros)" vira "Oval (2 carros)" (`RenameForKind`, que tira o sufixo antigo). Assim, salvar a adaptada **não sobrescreve** a original na biblioteca, que tem um arquivo por nome. Nome vazio continua vazio.
- A **identidade da pista muda** (só as de 4 e 6 têm prefixo na identidade: `f4|` e `f6|`): a pista adaptada é outra pista para os recordes e para os campeonatos, que não misturam tipos. Os recordes da original ficam com a original.
- Pode mudar a corrida: a pista maior tem trilhos e curvas mais longos, e o campeonato precisa de pistas do mesmo tipo (se quiser reaproveitar uma pista num campeonato de 2, adapte-a para 2).
- A pista adaptada fecha, tem as mesmas peças sobrepostas ou não e cabe na mesma mesa (em células); só o tamanho no mundo muda.
- Testes: pendentes na tela (a Unity ficou sem responder durante esta etapa). O código compila.

## 33. Refatoração da aba Corrida (tamanho, carros e pilotos)

A aba **Corrida** ficou em blocos, de cima para baixo: **PISTA** (só pistas fechadas; as abertas ficam fora com uma nota), **TAMANHO DA PISTA** (2 · 4 · 6 trilhos: adapta qualquer pista fechada), **CARROS NA PISTA** (1 a 6), **PILOTOS** (um cartão por carro), **FORMATO** (voltas ou tempo) e **CORRIDA** (Largar, Voltar ao grid, relógio e placar). Os ajustes avançados ficam dobrados em **AJUSTES AVANÇADOS**. "Fechar circuito" só aparece no Construtor.

**Campos de `RaceSettings` (`RaceSim.cs`):**
- `raceFaixas`: tamanho escolhido (0 = o da própria pista). Zera quando a pista muda.
- `cars` (1 a 6): quantos carros entram. Os trilhos sobrando ficam vazios.
- `slots[]` (`PilotSlot { ai, skill }`): seis pilotos. Slot 1 é o jogador; slot 2 herda o antigo `bot`; os outros são IA. `FixSlots()` completa a lista ao carregar. `bot34` e `cars4` ficaram sem uso.

**Adaptar** (`RaceController.Adapted(save, faixas)`): copia a pista com `faixas` trocado. A identidade muda (`f4|`/`f6|`), então ela é outra pista para os recordes. Com `TrackMath.Faixas(f)` → 2/4/6.

**Pilotos:** cada cartão tem a faixa de cor do trilho, o seletor Jogador/Robô e a qualidade (`SliderInt`, com a palavra de nível). Teclado só para os 4 primeiros humanos; o 5º e o 6º são de controle ("Só com controle"). Com um carro só, o modo é treino contra o relógio.

**Campeonato (offline e online):** o tamanho é livre até começar. Escolhido o tamanho, as etapas já no rascunho são adaptadas (`FitDraftStages`; online: `OnlineKind` reenvia as etapas). Qualquer pista fechada entra, e cada etapa é adaptada ao tamanho do campeonato ao ser adicionada. Ao sortear, o host procura a pista que, adaptada, tem a identidade da etapa.

**Testes (Unity, Play mode, dados reais restaurados depois):**
- Oval adaptada para 4, 6 e 2 trilhos continua fechada com as identidades `6bcdca3d`, `265259f3` e `a34f4cb9`.
- 6 trilhos com 5 carros: 5 presentes. Voltando a 2 trilhos: 2 presentes (o número de carros é mantido).
- Troca de pista zera `raceFaixas`.
- 4 trilhos com 3 carros: `aiSkill` = `[0, 85, 40, 0, 0, 0]`; 3 cartões de piloto; 3 pistas na lista (1 aberta escondida, com nota).
- 1 carro, voltas: concluída em 21,5 s, 2 voltas. 1 carro, tempo: concluída em 60 s, distância 5,57, pista girada para a 4ª faixa.
- Campeonato e online: a lógica foi escrita e compila, mas **não foi testada em Play mode** nesta etapa.

## 34. Minimapa da corrida (só Unity)

Um mapa esquemático da pista no canto superior direito da mesa, logo abaixo do botão **Câmera**. Mostra o traçado visto de cima, com um ponto por carrinho na cor do painel dele. **Não é uma câmera:** é um desenho 2D (`Painter2D`), então não se mexe com a vista, não gira e não tapa nada do que está na mesa. Funciona na aba Corrida, no Campeonato e na corrida online.

**Arquivos:**
- `Assets/Autorama/Scripts/Race/RaceMinimap.cs`: a classe `RaceMinimap : VisualElement`.
- `Assets/Autorama/Scripts/Race/RaceController.cs`: `UpdateMinimap()` (chamado no fim de `PlaceCars`, que roda em todo quadro, inclusive no construtor) e a criação do elemento em `BuildUI`.
- `Assets/Autorama/UI/Construtor.uss`: a classe `.minimap`.

**Posição e tamanho (USS):** `position: absolute; top: 56px; right: 12px; width: 200px; height: 200px`, borda `--borda`, cantos de 12px. O `top: 56px` deixa o botão da câmera (34px a partir de 10px) livre.

**Traçado:** lido dos caminhos dos trilhos (`RaceSim.paths[k]`, `LanePath`), não de `TrackLayout`. Assim vale para qualquer tamanho (2, 4 ou 6 trilhos) e para a pista adaptada, sem código extra. Cada trilho é amostrado a cada `Step = 0,25` célula (`Step × sim.Scale` no mundo, `LanePath.At(d).pos`). Antes era 0,25 no mundo: na pista de 8, eram 16× mais pontos que na de 2. A caixa do traçado é o menor retângulo que contém os trilhos, com meia unidade de folga.

**Orientação:** igual à mesa de cima. A coordenada `z` do mundo cresce para cima na tela (`oy + (box.yMax − z) · k`), a mesma regra da miniatura de pista salva (`TrackThumb`, seção 6).

**Escala:** `k = (lado − 2 · Pad) / max(largura, altura)` da caixa, com `Pad = 10` px. A pista ocupa o maior lado possível e fica centrada.

**Desenho, de baixo para cima:**
1. Fundo arredondado, `rgb(22, 28, 25)` com alfa 0,88.
2. Asfalto: cada trilho como traço de 6 px, cinza `rgb(69, 79, 74)`.
3. Linha clara de 1,5 px no centro de cada trilho, `rgb(184, 194, 188)` com alfa 0,7.
4. Chegada: um tracinho branco de 8 px na bandeirada do trilho 1 (`LanePath.marks[0]`).
5. Carrinhos: um círculo escuro de raio 6 px e, por cima, um de raio 4,5 px na cor do carrinho. A cor vem de `pads[k].root.resolvedStyle.borderTopColor` (a mesma do cartão do HUD).

**Atualização:** `RaceMinimap.Refresh()` recalcula a posição de cada carrinho com `RaceSim.CarPose(k)` (inclui o carrinho fora da pista, que aparece onde está) e redesenha só a camada dos pontos (`dotLayer`, filho do `canvas` que o cobre inteiro, `DrawDots`). O traçado (`canvas`, `DrawTrack`) só é tesselado de novo quando muda: `EnsureTrack` chama `canvas.MarkDirtyRepaint()`, e a UI redesenha sozinha quando a janela muda de tamanho. Antes, os dois passos de traço de todos os trilhos eram refeitos a cada quadro: na pista de 8 (8 trilhos, caminho 4× maior), isso travava a corrida. O traçado só é refeito quando os caminhos mudam (`builtFor` guarda a referência dos `LanePath`; `SetTrack` cria caminhos novos). Carrinho sem trilho ou fora da corrida (`present[k] = false`) não aparece.

**Quando aparece:** `panel.RaceMode` e `sim.Ready`. No construtor, o minimapa fica escondido; ao entrar na aba Corrida, aparece.

**Código principal (`UpdateMinimap`):**
```csharp
bool show = panel != null && panel.RaceMode && sim != null && sim.Ready;
minimap.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
if (!show) return;
for (int k = 0; k < RaceSim.MaxCars; k++) miniColors[k] = pads[k] != null ? pads[k].root.resolvedStyle.borderTopColor : Color.white;
minimap.SetSim(sim);
minimap.SetLaneColors(miniColors);
minimap.Refresh();
```

**Testes (Unity, Play mode, pista de exemplo "oval"):**
- Aba Corrida com o oval: o minimapa aparece no canto com o traçado e os dois carrinhos no grid (vermelho e azul). Não foi testado o construtor (o minimapa deve sumir lá, pela regra de `UpdateMinimap`).
- Durante a corrida: o carrinho do robô (azul) aparece na parte de cima do traçado, perto da chegada; o carrinho do jogador (vermelho), fora da pista, aparece no lugar em que está, fora do traçado. Captura: `Assets/Temp/minimap2.png` (apagada depois).
- O carrinho que sai da pista continua no minimapa; o traçado não some quando ele roda.
- Compila sem erros (`script recompile` completo e `typeof(RaceMinimap)` acessível).

**O que falta:** não há ícone de posição por volta nem marcação de pista com altura (o mapa é plano, como uma planta). Se fizer falta, a próxima melhoria é mostrar a diferença de altura com a cor do traço ou um sombreado.

## 35. Minimapa solto e aba de pilotos

O minimapa da seção 34 virou uma **janela solta** sobre a mesa. Cada jogador põe onde quiser e muda o tamanho. Abaixo do mapa há uma aba **Pilotos** que abre e fecha com as infos de cada carrinho.

**Arquivos:** `Race/RaceMinimap.cs` (a janela inteira: cabeçalho, mapa, canto de redimensionar, aba), `Race/RaceSim.cs` (`Travel[]`, e os campos `miniX`, `miniY`, `miniW`, `miniOpen` em `RaceSettings`), `Race/RaceController.cs` (`UpdateMinimap`, que passa nomes, cores e a ordem), `UI/Construtor.uss` (classes `.minimap-*`).

**Arrastar:** segure o cabeçalho ("MINIMAPA · ⠿ arraste") e mova. A posição é guardada em `RaceSettings.miniX/miniY` (pixels no painel) só ao soltar o botão. Fica sempre dentro da tela: `ApplyPos` prende `x` em `[0, largura − miniW]` e `y` em `[0, altura − 24]`, então o cabeçalho nunca some.

**Redimensionar:** o quadradinho no canto inferior direito do mapa. A largura vai de **220 a 460 px** (`MinW`, `MaxW`) e a altura do mapa é igual à largura. Guardada em `miniW`. Padrão 240.

**Primeira vez:** sem posição salva (`miniX < 0`), a janela nasce no canto superior direito da mesa, a 12 px da borda e 56 px do topo (abaixo do botão **Câmera**).

**Aba Pilotos:** o botão "Pilotos ▸/▾" abre e fecha a lista. A escolha fica salva em `miniOpen`. Cada linha tem duas partes:
- cima: bolinha na cor do carrinho, posição (`1º`, `🏁` para quem venceu), nome e volta (`Volta 2/5`, `Chegou`, ou `2 v · T1` no tempo);
- baixo: **última volta**, **melhor volta** (`RaceController.Fmt`, o mesmo formato do HUD) e **distância percorrida** em metros.

As linhas seguem a ordem da corrida (`Order()`): quem está na frente aparece primeiro. Carrinho que não está na pista (`present[k] = false`) não aparece.

**Distância (`RaceSim.Travel`):** em cada passo da física, `Travel[k] += c.v · dt` (só quando o carrinho está no trilho, `OnSlot`). Zera em `Reset()`. A conversão para metros é `Travel × cellCm / 100` (`cellCm` do construtor). Vale nas duas escalas porque a unidade do mundo já carrega o tamanho físico da célula (na pista de 4, a célula tem o dobro do mundo e o dobro da largura). Na corrida por tempo a distância soma as manches.

**Código (`RaceMinimap.Refresh`, chamado em `UpdateMinimap`):**
```csharp
minimap.Refresh(sim, set, miniNames, miniColors, Order(), builder != null ? builder.cellCm : 15f);
```

**Limite:** `Travel` é contado pela física local. Na corrida online, o visitante recebe as posições prontas (`NetSync`) e não passa pelo `Step` dessa parte, então a distância dele pode ficar em zero. A volta e a posição continuam certas, porque vêm do estado do carrinho.

**Testes:**
- Compila: `typeof(RaceMinimap)` acessível depois de `script recompile`.
- Play mode, oval, corrida em andamento, aba aberta: o mapa com os dois carrinhos, a lista "1º JOGADOR 1 / 2º ROBÔ" e a volta "1/3" aparecem. Captura feita (`mini5.png`, apagada depois). Nas linhas, "última" e "melhor" ainda estavam em "—" (nenhuma volta concluída) e a distância em 0,0 m, como esperado no início da corrida.
- **Correção (troca de pista):** `EnsureTrack` chamava `SameAs(builtFor)`, que comparava a lista com ela mesma, então o traçado da primeira pista ficava para sempre e os pontos dos carrinhos andavam fora do desenho. Agora é `if (builtFor != null && SameAs(sim.paths)) return;`. Corrida, campeonato e online usam o mesmo `sim`, o mesmo `SetTrack` (`OnTrackChanged`) e o mesmo `PlaceCars` → `UpdateMinimap`, então a correção vale para os três. Teste (`script eval`, pista de 63 peças, depois `SetTrack` com o primeiro terço dela): antes, a caixa do traçado ficava igual (64,54 × 30,69) e `builtFor[0]` não era o caminho atual; depois, a caixa muda para 41,29 × 23,92 e `builtFor[0] == sim.paths[0]`. Não foi testado em Play mode nem numa sala online de verdade.
- **Pendente:** arrastar e redimensionar com o mouse, e a posição salva voltando depois de reiniciar o Play. Não foi testado porque o Editor parou de responder às chamadas de teste nesta sessão. Também falta conferir a distância depois de algumas voltas e a corrida online.

## 36. Teclas dos jogadores (tela de opções, só Unity)

Pedido: o controle de teclado mudou para **A = acelerar 100%**, **S = meia aceleração (60%)** e **Espaço = recolocar**, e os jogadores 1 a 4 precisam poder trocar as próprias teclas numa tela de opções. Depois entrou uma quarta ação, o **turbo** (seção 37): D, J, → e 6 do numérico; em `Controles` são 4 ações por jogador (`Acoes`) e 16 números salvos. Os controles de gamepad não mudaram.

**Padrões** (`Race/Controles.cs`, `Padrao`):

| Jogador | Acelerar 100% | Meia aceleração | Recolocar |
|---|---|---|---|
| 1 | **A** | **S** | **Espaço** |
| 2 | **L** | **K** | **;** |
| 3 | **↑** | **↓** | **Shift direito** |
| 4 | **8** do numérico | **5** do numérico | **0** do numérico |

Os jogadores 5 e 6 (pista de 6) continuam só com controle (`Controles.Get` devolve `Key.None` para eles).

**A meia aceleração** usa o ajuste `RaceSettings.halfGas` (20–90%, padrão **60%**). Ele já existia; antes a tecla era Q/O. Mudar o ajuste muda a meia de todos os jogadores.

Parado na meia (ou no gatilho abaixo de 100%), o tempo segurado (`CarState.hold`) fica preso no nível: `hold = g · ramp / Accel`. Assim, passar de S para A faz o acelerador subir dali no ritmo de sempre (de 60% a 100% em 0,2 s com `ramp 0.5`), em vez de pular para 100% porque o `hold` tinha continuado a contar. Com o nível em 1 nada muda.

**Classe `Controles` (static, sem cena):**
- `Get(jogador, Acao)`: a tecla. `Set(jogador, Acao, Key)`: se a tecla já era de outra ação, as duas **trocam** (nenhuma fica sem tecla por engano).
- `Reservada(Key)`: Enter, Enter do numérico, Esc e "nenhuma" não podem ser de jogador (Enter larga, Esc fecha a tela).
- `Restaurar()`: volta aos padrões. `Nome(Key)`: o nome curto para botões ("Espaço", "↑", "8 num.").
- Salvo em `PlayerPrefs` na chave `autorama.teclas`, como os outros ajustes da corrida. JSON com 12 inteiros (`Key` como número), nessa ordem: jogador × 3 + ação.

**Tela (`RaceController.BuildKeysUI`, `UI/Construtor.uss` `.keys-*`):** o menu inicial (`BuilderPanel.BuildStartMenu`) tem o botão **Opções**, que dispara `BuilderPanel.OptionsRequested` e abre a tela (`RaceController.ShowKeys`, sobre o menu). A tela tem o título "OPÇÕES", a seção "TECLAS DOS JOGADORES" com uma linha por jogador e três botões por linha (Acelerar, Meia, Recolocar). O botão **Sair** do menu inicial fecha o jogo (`QuitGame`: `Application.Quit`, no Editor para o Play mode).
- Clique no botão: ele mostra "aperte…". A próxima tecla apertada vira a tecla da ação (`KeysUpdate`, chamado no início do `Update`, antes do modo online).
- **Esc** cancela a espera; sem espera, fecha a tela. **Fechar** e **Restaurar padrão** também.
- Enquanto a tela está aberta, `keys = false` no `Update`: nenhuma tecla de corrida é lida, nem Enter. Os botões de tela e o gamepad continuam valendo.
- Os cartões de cada jogador, o texto "COMO PILOTAR" (`helpLabel`) e os botões ACELERAR/Recolocar são redesenhados na hora (`KeysChanged`).

**Online** (`RaceController.OnlineRace.cs`): cada jogador no online pilota o seu carrinho e aceita as teclas de **qualquer** conjunto (`AnySetPressed` / `AnySetWasPressed`), como já era antes com A, L e Espaço. Os textos da sala e da bateria mostram as teclas do jogador 1.

**Campeonato:** os cartões das baterias (`RaceController.Champ.cs`) mostram as teclas de cada humano na ordem dos trilhos. A tela de teclas só abre pela aba Corrida, mas vale para o campeonato também.

**Código principal:**
```csharp
// Quem pilota com quais teclas (KeySet = ordem dos humanos na pista)
static Key GasKeyAt(int ks)     => Controles.Get(ks, Controles.Acao.Acelerar);
static Key HalfKeyAt(int ks)    => Controles.Get(ks, Controles.Acao.Meia);
static Key ReslotKeyAt(int ks)  => Controles.Get(ks, Controles.Acao.Recolocar);

// Captura: a próxima tecla apertada vira a da ação
for (int i = 0; i < kb.allKeys.Count; i++)
{
    var kc = kb.allKeys[i];
    if (!kc.wasPressedThisFrame || kc.keyCode == Key.None) continue;
    if (Controles.Reservada(kc.keyCode)) { /* avisa e espera outra */ return; }
    Controles.Set(capJ, (Controles.Acao)capA, kc.keyCode);
    capJ = -1; KeysChanged(); return;
}
```

**Testes feitos:**
- Compila: `unity command script recompile` terminou sem erro, e `typeof(RaceController).GetMethod("BuildKeysUI")` existe.
- Lógica (`script eval`): `Set(jogador 2, Meia, A)` com A sendo de P1 Acelerar: P2 meia = A e P1 acelerar = K (a tecla antiga de P2 meia, troca). Depois `Set(P1, Acelerar, S)` com S sendo de P1 meia: P1 acelerar = S e P1 meia = K. `Reservada(Enter)` = verdadeiro. Jogador 5 sem tecla (`None`). `Restaurar()` volta A (P1 acelerar) e K (P2 meia).
- **Não testado no Play mode** (a tela, a captura por tecla real e o online com teclas de outro conjunto ainda não foram vistos rodando). Próximo passo: abrir a aba Corrida, abrir a tela, trocar uma tecla e correr.

**O que falta:** não há tela de opções para o gamepad. Não há cor de conflito na tela (a troca é silenciosa, o outro botão mostra a tecla nova).

## 37. Turbo (só Unity)

Pedido: um terceiro botão de aceleração, **A · S · D**, com o **D sendo o turbo**. O turbo começa zerado e enche um pouco a cada vez que o carrinho sai da pista. A ideia é ajudar quem fica para trás, como os itens do Mario Kart. Enquanto o jogador segura, o turbo é gasto e soma velocidade.

**Regras:**
- Cada carrinho tem um **tanque** de 0 a 1 (`CarState.turbo`). Zera a cada largada (`Reset`). Na corrida por tempo ele continua de uma manche para a outra.
- **Enche a cada saída de pista** (`Deslot`, só com a prova valendo), mais para quem está atrás: de `TurboGainMin = 0,2` (o líder) a `TurboGainMax = 0,5` (o último e longe). A conta (`RaceSim.TurboGain`) olha **a posição e a distância até o líder**, metade cada (37.2). Sozinho na pista: 0,35. Saída por batida também conta.
- **Segurar o turbo** acelera a 100% e, enquanto há carga, o carrinho busca `(1 + TurboBoost) × vmax`, com `TurboBoost = 0,25`. O tanque cheio dura `TurboTime = 3 s`. Sem carga, o botão é só um acelerador a 100%. Fica assim: S = 60%, A = 100%, D = 100% + turbo.
- Só gasta no trilho, com a prova valendo (`Phase.Running`) e o acelerador subindo (`T > 0`).
- **Volta com turbo não vale como tempo**: aparece como "última", conta para a prova, mas não entra em melhor volta, `bestT`, recordes nem dispara `LapDone` (`CarState.turboLap`). Os recordes continuam sendo de voltas sem turbo.
- **IA**: usa o turbo quando nenhuma curva nos próximos 3,5 de pista pede freio nem na velocidade com turbo (`need > vmax × 1,25`).
- **Ajuste**: `RaceSettings.turbo` (padrão ligado), caixa "Turbo (enche a cada saída de pista)" em Opções (menu inicial, REGRAS DA CORRIDA; antes em AJUSTES AVANÇADOS da aba Corrida, seção 84). No campeonato e no online ele é uma regra, como a colisão (37.1).

**Controles:** quarta ação em `Controles` (`Acao.Turbo`, 4 por jogador). Padrão: jogador 1 **D**, jogador 2 **J**, jogador 3 **→**, jogador 4 **6 do numérico**. No controle: **X/□** ou **RB**. Na tela: a barra **TURBO** do painel do jogador é o tanque e também o botão (segurar com o mouse ou o dedo). Teclas salvas antes do turbo (12 números) são lidas e o turbo entra com o padrão; se a tecla padrão já estava em uso, o turbo fica sem tecla até o jogador escolher em Opções.

**Física (`RaceSim.Step`, no trilho):**
```csharp
bool tb = set.turbo && c.boost && c.turbo > 0f && c.T > 0f && phase == Phase.Running;
float top = set.vmax * (tb ? 1f + TurboBoost : 1f);
if (tb) { c.turbo = Mathf.Max(0f, c.turbo - dt / TurboTime); c.turboLap = true; }
float a = (c.T == 0f ? -(Brake * c.v + Brake0) : Accel * (c.T * top - c.v)) - SlopeG * here.slope;
```
Sem turbo apertado a conta é a de antes: a física e os recordes não mudam.

**Online:** o visitante manda `tb` (turbo apertado) na mensagem `in`; o servidor Node repassa (`tb: !!m.tb`) e o da Steam já repassa o JSON inteiro. O snapshot leva `tb` (carga do tanque) e `bo` (botão) em `NetCar`; o tanque do visitante é sempre o do host. Cliente antigo não manda `tb`: vale "solto".

**Testes (`script eval`, oval, sem colisão, passo de 0,02 s):**
- Depois da largada o tanque está em 0.
- Tanque cheio e turbo apertado, 1,2 s de reta: 14,88 cél/s contra 12,99 do carrinho sem turbo (teto de 17,5 contra 14). `turboLap` fica verdadeiro.
- Os dois no fundo até um sair: o que saiu estava atrás e ganhou 0,50; o outro ficou com 0.
- Com `set.turbo = false`: mesma velocidade de sempre (12,74) e o tanque não gasta.
- Teclas: P1 turbo D, P2 turbo J; A e Espaço continuam.
- `npm test` do servidor passou.
- **Não testado no Play mode**: a barra TURBO na tela (inclusive se cabe no painel de 6 carros), a tecla real, o controle e uma corrida online com turbo.

**O que falta:** não há efeito visual de turbo (os sons estão em 37.1). Os números (ganho, 25%, 3 s) são um primeiro chute e pedem afinação jogando.

### 37.1 Turbo como regra (ligar ou desligar) e sons

**Regra, como a colisão.** O turbo agora segue o mesmo caminho da opção "Colisão entre carrinhos":
- **Corrida livre:** caixa **Turbo** em Opções, REGRAS DA CORRIDA (`RaceSettings.turbo`, padrão ligado). Vale na hora.
- **Campeonato:** `ChampRules.turbo`, copiado dos ajustes da aba Corrida quando o campeonato começa e fixo até o fim. A ficha de regras mostra "turbo ligado/desligado". Campeonato salvo antes (sem o campo) fica com turbo **ligado**.
- **Online:** o host manda `turbo` no `start` (`NetOut.turbo`), o servidor põe em `rules.turbo` (`m.turbo !== false`: cliente antigo, sem o campo, vale ligado) e todos recebem em `NetRules.turbo`. A Steam (`SteamTransport`) faz o mesmo. O texto das regras da sala mostra o turbo.
- Desligado: o tanque não enche nem gasta, a barra TURBO some do painel e a tecla de turbo não faz nada (`tb = sim.set.turbo && TurboHeld`).

**Sons (`RaceController.Audio.cs`, sintetizados como os outros):**
| Som | Quando | Como é feito |
|---|---|---|
| Sopro (`jet[k]`, laço por carrinho) | enquanto o tanque está sendo gasto | o chiado do motor mais forte, pulsando a 14 Hz, com 930 e 941 Hz por dentro; o tom sobe com a velocidade (0,9 a 1,25); volume 0,30 (0,22 com mais de 2 carros) |
| Ligar (`turboOnClip`) | no quadro em que o turbo começa a soprar | 0,35 s, nota que sobe de 300 a 1500 Hz com ar no fim |
| Tanque (`turboFillClip`) | quando a carga sobe mais de 5% de um quadro para o outro (saída de pista) | 0,3 s, três notas subindo: 700, 930, 1240 Hz |

O carrinho de robô toca os três a 40% do volume. Todos seguem o volume geral (`set.volume`).

**Testes:**
- Compila. `JsonUtility`: regras de campeonato sem o campo → `turbo = true`; regras de rede com `"turbo":false` → `false`; `NetOut` novo sai com `"turbo":true`.
- `npm test` do servidor passou.
- **Não testado:** os sons não foram ouvidos (só gerados em código) e nada disso foi visto no Play mode. O volume e o timbre pedem ajuste de ouvido.

### 37.2 Ganho do turbo pela distância até o líder

Pedido: só pela posição o ganho era injusto. Numa corrida de dois, o segundo colado no líder ganhava o máximo (0,5), igual a um segundo que estivesse uma volta atrás. Agora a conta leva em conta também **a distância de quem recebe até o primeiro colocado**.

**Regra (`RaceSim.TurboGain`):**
- `pos` = carrinhos à frente ÷ (carrinhos na prova − 1): 0 para o líder, 1 para o último.
- `gap` = (`Dist` do líder − `Dist` do carrinho) ÷ `TurboGap`, preso em 0..1. `Dist` é em **voltas**, então `TurboGap = 0,5` quer dizer: meia volta atrás já conta como "longe". Em voltas (e não em células) a regra vale igual em pista curta ou comprida.
- fator = `Lerp(pos, gap, TurboGapWeight)`, com `TurboGapWeight = 0,5` (metade cada).
- ganho = `Lerp(TurboGainMin, TurboGainMax, fator)`. O líder continua em 0,2 (posição 0, distância 0). Sozinho na pista: 0,35.

```csharp
public const float TurboGap = 0.5f, TurboGapWeight = 0.5f;

float pos = ahead / (float)(n - 1), gap = Mathf.Clamp01((lead - d) / TurboGap);
return Mathf.Lerp(TurboGainMin, TurboGainMax, Mathf.Lerp(pos, gap, TurboGapWeight));
```

**Testes (`script eval`, oval de 6, posições postas à mão):**

| Cenário | Ganho de cada um (do líder ao último) |
|---|---|
| 6 colados (0,02 volta entre cada) | 0,200 · 0,236 · 0,273 · 0,309 · 0,345 · 0,382 |
| 6, o líder uma volta à frente do bolo | 0,200 · 0,380 · 0,410 · 0,440 · 0,470 · 0,500 |
| 2 carrinhos, o segundo 0,06 volta atrás | 0,200 · 0,365 (antes: 0,500) |
| 2 carrinhos, o segundo 0,6 volta atrás | 0,200 · 0,500 |
| Sozinho | 0,350 |

**Não testado no Play mode.** `TurboGap` e `TurboGapWeight` são um primeiro chute: para a distância pesar mais, suba `TurboGapWeight` (1 = só distância); para exigir mais atraso antes do ganho cheio, suba `TurboGap`.

---

## 38. Fim da versão HTML

O construtor em HTML (`html/index.html`, um arquivo só em SVG) foi a versão de referência até a seção 22: toda regra nascia lá e era portada para a Unity. Da seção 23 em diante os recursos novos (online, Steam, pistas de 4 e 6 carros, corrida por tempo, 3D, som, minimapa, teclas, turbo) foram feitos só na Unity, e o HTML ficou congelado. Agora ele foi removido.

**O que saiu:**
- `html/index.html` e `ferramentas/teste-html.js` (o teste do HTML no Node com DOM falso).
- A regra "HTML e Unity iguais" do `CLAUDE.md`.

**Onde está:** na tag `html-final` (o commit `2ea4c10`, "Turbo"). Para ver ou rodar: `git show html-final:html/index.html > index.html`.

**O que não muda:**
- **JSON de pista:** mesmos ids das peças (`reta-curta`, `curva-longa-inclinada`…), mesmos campos (`altura`, `faixas`, `nome`) e mesmas coordenadas (Y para baixo, ângulo horário, convertidos no `TrackSave`). Pistas salvas e exportadas continuam abrindo.
- **Identidade da pista para os recordes:** FNV-1a de `id:sentido:altura`, com `f4|`/`f6|` nas pistas largas. Oval = `a34f4cb9`, 8 com ponte = `81546106`. Mudar isso apagaria os recordes guardados.
- **Física:** as constantes da seção 15 ficam no `RaceSim` e neste guia.
- **Texturas:** `ferramentas/gen-texturas.js` continua (gera as texturas da Unity; as cores vieram do HTML).

**Testes:** o que antes se testava no HTML sem navegador agora se testa com `script eval` no `RaceSim`, no `Champ` e no `TrackLayout`, que não dependem de cena.

---

## 39. Recordes no online e cartão antes da largada (só Unity)

Até aqui os recordes eram só do campeonato offline. Agora o campeonato online também grava, **em todos os computadores da sala**, e antes de cada largada aparece um cartão com os recordes.

### 39.1 Todos gravam

Ninguém recebe recorde pronto do host. Cada um faz a mesma conta com o resultado da bateria e grava no seu próprio `recordes.json`:
- **Host:** em `OnlineCommit`, antes de mandar `ev res`.
- **Visitante:** ao receber `ev res`, com os números do host.
- **Offline:** em `ChampSave`, igual a antes.

Os três chamam `HeatRecords(C, idx, res, online)` (`RaceController.Champ.cs`). Ela recebe só o `HeatResult[]` da bateria, não o `RaceSim`. Para o recorde de corrida, o `HeatResult` ganhou `fin` (a chegada; −1 se não chegou). Um host de versão antiga não manda `fin`: aí só o recorde de volta e o de trilho valem. As marcas `rec`, `raceRec` e `pb` que vêm do host são apagadas e recalculadas por cada um, contra os recordes que ele tem.

**A identidade da pista** do online é calculada por cada um a partir do JSON da etapa (`Champ.TrackHash`). O `hash` mandado pelo host não é usado.

**Confiança.** O host roda a física, então um host trapaceiro poderia mandar um tempo inventado. Por isso todo recorde feito online leva `Rec.online = true` e `Rec.host` (o nome do host). Na tela ele aparece com "online": "4,03 s BET · online" no cartão e "Beto online" no quadro "RECORDES DA PISTA". Os recordes offline continuam como antes (`online` falso). O recorde online ainda substitui o offline se for melhor.

**O que não mudou:** IA não bate recorde; volta com turbo não vale; recorde por trilho só com cruzamentos pares e sem ser por tempo.

### 39.2 Id fixo do jogador

Online, o id do piloto é o da sala (`"3"`, `"17"`…) e muda a cada vez. O melhor pessoal precisa de algo fixo:
- **Servidor Node:** `ChampFiles.PlayerUid()` cria uma vez um id de 32 letras e números (`Guid` "N") e guarda em `jogador.json`. Ele vai no `create` e no `join` (`NetOut.uid`). O servidor aceita `[A-Za-z0-9:-]{8,64}`, repassa em `players` e em `started` (`NetPlayer.uid`), e deixa vazio se for inválido ou se já houver alguém com o mesmo na sala.
- **Steam:** `uid = "steam:<SteamID>"`. O visitante não usa o que o host escreveu: se começa com `steam:`, refaz a partir do id do jogador.
- O `Pilot` ganhou `uid` (vazio no offline). A chave do melhor pessoal é `BestKey`: no offline o `id` do piloto (como antes); no online `"u:" + uid`. Sem `uid` (cliente antigo), o melhor pessoal online não é guardado.

### 39.3 Aviso de recorde durante a prova

No visitante, a volta completa (`LapDone`) pode vir da predição, não do host. Por isso no online o aviso "Recorde da pista!" / "Melhor volta pessoal!" vem de `OnlineLapFlash`: ele guarda a melhor volta de cada carro (`seenBest`) e avisa quando ela cai. No host, ele roda depois do `Step`; no visitante, depois de cada snapshot. `seenBest` zera a cada bateria e a cada "Correr de novo". A conta do aviso é a mesma do offline (`LapFlash`).

### 39.4 Cartão antes da largada

Em `RaceController.Records.cs`. Aparece na faixa do meio da mesa com a corrida parada (`Idle`) e a pista fechada, e some quando acendem as luzes do 3, 2, 1.

- **Campeonato (offline e online):** título "Recordes · <etapa>". Linhas:
  - "Volta" com o recorde da pista;
  - "N voltas" com o recorde de corrida (não aparece por tempo);
  - uma linha por piloto da bateria, com a cor dele: "Ana · Trilho 1 | trilho 4,10 s ANA | seu melhor 4,30 s". Sem recorde no trilho: "trilho sem recorde". Sem volta guardada: "primeira vez aqui". Sem recorde por trilho (cruzamentos ímpares, por tempo), a coluna do trilho some.
- Se a faixa já tinha algo a dizer (quem venceu a etapa anterior), o título fica o dela e o cartão entra embaixo.
- **Corrida livre:** "Recordes da pista", só se a pista tiver recorde de volta. Mostra a volta, a corrida com as voltas escolhidas (se houver) e o recorde de cada trilho. A identidade da pista é recalculada só quando `builder.Info` muda.
- O cartão usa as classes do resultado (`res-table`, `res-row`, `res-name`, `res-cell`) e se redesenha só quando o texto muda (`recCardSig`).
- Os botões do resultado ("Correr de novo", "Trocar pista") começavam visíveis e só sumiam depois da primeira corrida; com o cartão eles são escondidos (`DrawResult(false)`).

### 39.5 Testes feitos

- **`HeatRecords` (Play mode, `script eval`, com um `RecordsFile` vazio no lugar do do jogador):** bateria online, Ana (com `uid`) 4,5 s e chegada 14 s, Beto (sem `uid`) 4,2 s e 15 s. Resultado: volta 4,2 BET com `online` e o host, 3 voltas 14 ANA, trilhos 4,5 e 4,2, melhor pessoal só de `u:uid-ana`. Segunda bateria (offline, trilhos trocados): a marca `rec` que veio ligada foi zerada; Ana 4,3 não bateu 4,2; o recorde de 3 voltas foi para 13,5 ANA com `online` falso; os trilhos não mudaram (4,6 e 4,3 piores).
- **Tela (Play mode):** corrida livre no oval (por tempo) com recorde: cartão "Recordes da pista" só com a volta, "4,20 s BET · online". Campeonato offline no oval com 2 pilotos: as quatro linhas (volta online, 3 voltas, Ana com trilho e melhor pessoal, Beto com "primeira vez aqui"), e sem os botões do resultado.
- **Servidor:** `node --check` nos dois arquivos. Entrou no `teste.js` a verificação do `uid` em `started` (o do host vai; repetido e inválido ficam vazios), mas o `npm test` **não rodou**: nesta máquina não havia `npm` nem `node_modules`.
- **Não testado:** uma corrida online de verdade entre dois computadores (o `OnlineSmokeTest` precisa do servidor rodando) e a Steam.

## 40. Listas de pistas com altura máxima

As listas que mostram miniaturas de pista (biblioteca do construtor, pistas e etapas do campeonato, pistas da corrida, e no online: pistas disponíveis, etapas e sugestões) estavam empilhando tudo e cresciam sem limite. Agora cada uma fica numa `ScrollView` com `max-height: 300px` (classe `.lista-pistas`, em `UI/Construtor.uss`), com rolagem vertical e sem rolagem horizontal.

- **Código:** `BuilderPanel.Caixa(parent)` cria a `ScrollView` e a adiciona ao pai; o conteúdo continua sendo um `VisualElement` (`El`) dentro dela, então o `Clear()` das listas segue igual.
- **Onde:** `BuilderPanel` (biblioteca), `RaceController.Champ` (etapas, pistas disponíveis, etapas da corrida), `RaceController` (pistas da corrida), `RaceController.Online` (etapas, pistas disponíveis e sugestões).
- **Constante:** altura máxima de 300 px (cerca de 6 linhas de 42 px de miniatura com espaço).

## 41. Online mais robusto (protocolo 2, só Unity)

Cinco mudanças no campeonato online, nos dois transportes (servidor Node e Steam). O protocolo passou para **2** (`OnlineClient.Protocol` e `PROTOCOL` no servidor): cliente antigo e servidor novo não se falam.

### 41.1 Botão preso, snapshot fora de ordem, resultado perdido

- **Botão com prazo.** O host guarda quando chegou o último `in` de cada visitante (`remoteInAt`). Sem `in` há mais de **1 s** (`InTimeout`; o visitante repete a cada 0,25 s), o botão dele conta como solto. Antes o carrinho seguia acelerando até o servidor perceber a queda (15 a 30 s).
- **Número do snapshot.** O host numera cada snapshot (`NetSnap.sq`, `snapSeq`). O visitante descarta o que tiver número menor ou igual ao último aplicado (`lastSq`). Na Steam o snapshot vai sem confiabilidade e pode chegar fora de ordem. O número recomeça com cada host; o visitante zera `lastSq` quando o host muda e a cada sync.
- **Sync.** O visitante pede o campeonato ao host (`{t:"sync"}`, no máximo a cada 3 s no cliente e 1 por segundo no servidor e na Steam) quando:
  - chega um `ev res` de outra bateria;
  - os snapshots vêm de outra bateria há mais de 1,5 s;
  - entra numa sala com o campeonato andando.

  O host responde com `ev` `k:"sync"` só para quem pediu (`to`): o resultado de cada bateria (`heats`, uma `NetHeatRes` por bateria, vazia se não foi salva) e, por ter sido pedido, `title`, `rules`, `pilots` e `stages` com o JSON (o `started` guardado em `startedMsg`). O visitante substitui os resultados pelos do host e recarrega a bateria da vez (`OnlineApplySync`). Os recordes das baterias que ele perdeu não são gravados.
- **Placar só do host.** O visitante roda o `RaceSim` para prever o movimento, com `sim.mirrored = true` (posto a cada quadro em `OnlineRunUpdate`; o resto do jogo põe `false`). Nesse modo o `RaceSim` não conta volta (`CountLap`: voltas, última e melhor volta, chegada, vencedor, tanque por volta), não soma saída de pista (`offs`) nem batida (`hits`) e não fecha a manche por tempo (`EndManche`). Tudo isso chega só no snapshot. Antes a predição gravava a própria volta (com o relógio e o turbo locais) até o snapshot seguinte. Nesse intervalo, as fichas, as etiquetas do F1 e a narração mostravam um tempo de volta diferente do placar. O som da volta do visitante toca quando o snapshot traz uma volta a mais.
- **Servidor:** o `ev` não tem o limite de 16 KB do snapshot (o sync leva as pistas; vale o limite de 2 MB da mensagem). O mapa de salas criadas por endereço (`creates`) é limpo a cada ping.

### 41.2 Snapshot binário

O snapshot vai em binário, em base64 no campo `b` (`NetSync.Encode` / `Decode`; `Decode` devolve `null` para lixo ou formato desconhecido). O formato começa com um byte de versão (`Format = 1`).

| Parte | Bytes |
|---|---|
| Cabeçalho: formato, bateria (`ushort`), fase, vencedor (`sbyte`), manche, `t`, `rt`, `sq` (`int`), número de carros | 19 |
| Carro no trilho: `s v hold T slip` (float), 1 byte de bandeiras (`held contact bo ld`), `side`, `mode`, `gp`, `tb` (0–255), `exitS lapStart hitFx`, `cross laps offs hits` (16 bits), `lastLap best finish`, `lane`, `cb`, eco `ec` (int) e `ea` (ushort) | 66 |
| Fora da pista (`mode` Off): `fx fy fvx fvy flyH flyW flyZ` | +28 |
| Voltando (`mode` Returning): `bx by backH backY backT` | +20 |
| No ar depois do salto (bandeira `ar`, bit 16; seção 42): `ay avy` | +8 |

O JSON antigo tinha ~600 bytes por carro. Agora o snapshot inteiro de 6 carros cabe num pacote da Steam (menos de 1.200 bytes), então não é fragmentado nem perdido por inteiro quando se perde um pedaço.

### 41.3 Latência pelo eco e correção suave

- O visitante manda no `in` o relógio dele (`ts`, `NetSync.ClockMs`). O host devolve, no carro de cada visitante, o último `ts` (`ec`) e há quantos ms ele chegou (`ea`). O visitante calcula a ida e volta: `agora − ec − ea` (`NetSync.Rtt`, média com peso 0,1). Não precisa de relógio sincronizado: o relógio é sempre o do próprio visitante.
- O snapshot chega atrasado em cerca de meia ida e volta. O visitante guarda a predição do carro dele nos últimos quadros (`OwnHistory`, 128 registros) e compara o host com a predição de `lag = rtt/2` atrás, não com a de agora.
- Diferença menor que 1,5 célula (`OwnTolerance`): corrige **25%** dela (`Blend`) na posição e na velocidade, e soma a mesma correção a toda a história (senão o mesmo erro seria corrigido de novo no snapshot seguinte). Maior, ou modo/trilho diferente: copia o estado do host inteiro e zera a história, como antes.
- Sem eco ainda (começo da bateria, ou quem só assiste): vale a regra antiga (perto do host, fica a predição).
- **Bandeiradas do carro próprio.** A predição anda na frente do host; perto da linha ela já passou e o host não. Copiar só o `cross` do host com a posição prevista dava `Dist` uma volta a menos, e o placar pulava o próprio carro para trás (e o `CountLap` contava a volta de novo a cada snapshot). Depois do `Apply`, o carro próprio fica com `cross = max(cross do host, LineCount(s) − 1 + crossBase)`, a conta da posição prevista. Voltas, tempos e chegada continuam do host.

```csharp
// visitante, a cada snapshot
float r = NetSync.Rtt(snap.cars[lane], NetSync.ClockMs);
if (r >= 0f) { rtt = rtt < 0f ? r : Mathf.Lerp(rtt, r, 0.1f); ownHist.lag = rtt * 0.5f; }
NetSync.Apply(snap, sim, lane, ownHist);
// e depois de cada Step
ownHist.Add(Time.realtimeSinceStartup, sim.cars[lane]);
```

### 41.4 O host não trava a sala

- **Sozinho:** parado em "Largar" por **10 s** (`AutoStart`; era 20 s), o host larga; em "Salvar e seguir" por **10 s** (`AutoSave`), salva e segue. A dica do cartão mostra a contagem ("Larga sozinho em 8 s"), para todos.
- **Barra da largada** (`StartBarUI` em `RaceController.cs`, classes `start-bar*` da USS): com a corrida parada e a escolha do carro fechada, o cartão do meio mostra "Largada em N s" e uma barra amarela que esvazia até o 3, 2, 1 (`AutoLeftF`: o que falta, com fração, e o prazo). No host o texto diz "Enter larga agora". O visitante conta do momento em que o ev `cars` do host chega fechando a etapa (`OnlineApplyCars` zera o `phaseSince`), então os relógios batem com a diferença da latência.
- **Enter do host** (`OnlineEnter`): com a escolha do carro aberta, fecha a escolha (como o botão "Fechar a escolha"); depois, larga na hora, sem esperar o `AutoStart`.
- **Host que sai no meio:** o campeonato não acaba mais. No servidor Node o jogador mais antigo vira host ("…agora é o host: a bateria da vez recomeça"); na Steam é o novo dono do lobby (`AdoptRaceHost`). Quem vira host (`OnlineTakeOver`) manda a sua tabela a todos (`ev sync` sem `to` e sem as pistas), recomeça a bateria da vez e copia as etapas do campeonato para a lista do lobby (`takeOverStages`): ao voltar ao lobby elas vão para a sala (`SendStages`), porque na Steam o JSON das pistas ficava só no host antigo. Os outros zeram o número do snapshot e a latência (`OnlineHostChanged`).

### 41.5 Voltar de uma queda e assistir

- **Servidor Node:** na largada a sala guarda o lugar de cada piloto pelo `uid` (`r.seats`: id e cor). Com o campeonato andando o `join` é aceito: quem tem o `uid` de um piloto volta com **o mesmo id** e a mesma cor ("Hugo voltou à sala."), e os outros entram para assistir ("…entrou para assistir."). Se a conexão velha do mesmo `uid` ainda está na sala (a queda ainda não foi percebida), ela sai antes. Os lugares são esquecidos ao voltar ao lobby. A lista de salas continua mostrando só as que estão no lobby: no meio do campeonato se entra pelo código.
- **Steam:** o lobby fica aberto durante o campeonato e o id é o SteamID, então voltar é só entrar de novo (código ou convite). Quem entra com `state=racing` já aceita as mensagens do host (`Enter`).
- **Cliente:** quem recebe `joined` com a sala em `racing` pede o sync e abre o campeonato com o que vier. Se a conexão com o servidor Node cai no meio do campeonato, a aba tenta voltar sozinha à mesma sala, com o mesmo nome e `uid`: até **5 tentativas** (`RejoinMax`), a primeira depois de 1 s e as outras a cada 3 s, com o aviso "A conexão caiu. Tentando voltar à sala (1 de 5)…". Sair da sala, ou um erro de sala (ela acabou), cancela as tentativas.
- **Cuidado:** o `uid` dos pilotos aparece para todos da sala (`players`). Quem souber o `uid` de outro pode tomar o lugar dele no meio do campeonato. É um jogo entre amigos; se isso virar problema, o servidor precisa de um segredo separado do `uid`.

### 41.6 Testes

- **`SteamTransportTest`** (Editor, mundo falso com 3 jogadores e Steam de verdade com uma conta): tudo passou. Novas verificações: com o campeonato andando dá para entrar e assistir; o pedido de sync chega ao host com quem pediu, no máximo um por segundo; a resposta vai só a quem pediu, com as pistas e o resultado de cada bateria; o snapshot binário chega e o de visitante é ignorado; host que sai no meio passa a corrida ao visitante, com o aviso no chat e sem encerrar, e o novo host encerra quando quiser; convite com o campeonato andando ainda entra. A parte da Steam de verdade (criar sala, etapas, chat, cor, lista, privada, mensagem para si mesmo) continuou passando.
- **`OnlineSmokeTest`, a parte sem servidor** (`RunBinary` e `RunSyncAll`, por `script eval` com reflexão):
  - binário: cabeçalho e carros voltam iguais (com fora da pista e voltando); lixo, vazio e formato desconhecido viram `null`;
  - tamanho, com os carros fora da pista (o pior caso): 2 carros **295 bytes** (o JSON antigo tinha 1.187), 6 carros **799 bytes**. Na prova, com os carros no trilho, 2 carros ficam em ~242 bytes;
  - sincronização no oval, 3 voltas, mesmo resultado nos dois lados (fase, vencedor, voltas, saídas, toques, chegada e melhor volta) em todos os casos. A latência medida pelo eco bateu: 167 ms para 166 ms simulados, 300 ms para 300 ms.

    | Ida e volta, vmax | Desvio máx. do carro próprio, sem eco | Com eco |
    |---|---|---|
    | 166 ms, 14 | 0,89 célula | 0,86 célula |
    | 300 ms, 20 | 2,68 células | 2,35 células |

    O desvio é medido contra o host no mesmo instante, então inclui a vantagem natural da predição (o host recebe o botão atrasado). O eco tira a parte que vinha de comparar com o estado errado.
- **Servidor:** `node --check` nos dois arquivos (Node 22). O `teste.js` ganhou: o `ts` chega ao host; entrar com o campeonato andando para assistir; o sync vai ao host e é limitado; a resposta com `to` vai só a quem pediu e passa dos 16 KB; host que sai no meio passa a corrida ao próximo, e o novo host manda snapshots; piloto que volta recebe o id e a cor de antes; a conexão velha do mesmo `uid` sai; o fim esquece os lugares. `npm test` (Node 26.13.1): **61 verificações, tudo certo** (a do fim do campeonato agora conta o espectador que ficou na sala).
- **`OnlineSmokeTest` completo** contra o servidor rodando (`node servidor.js`): **67 verificações, todas passaram**, incluindo o sync de ponta a ponta pelo `JsonUtility` (pedido chega ao host com o id; a resposta chega com as duas pistas inteiras, hash `81546106` na segunda, os pilotos e o resultado de cada bateria) e o snapshot binário pelo servidor.
- **Não testado:** a tela com dois jogadores de verdade (voltar de uma queda, host que sai no meio, largar e salvar sozinho); a Steam entre duas contas.

---

## 42. Loop e rampa de salto

Duas peças novas que não sobem nem descem de nível (`PieceDef.GroundOnly`, sem botões de altura). Os dois podem ficar no alto, num nível plano (antes o salto no alto era marcado como sobreposição; a regra saiu de `Analyze`). Na pista de 4 a 8 os pilares do loop e do salto vão até a base da peça (`zIn · LevelHeight`), não até a volta nem até a rampa; no salto no alto o fundo da base é reto (`Foot`), na altura do nível menos a espessura. O fechar sozinho (tecla Q) não as usa. Pistas e recordes antigos não mudam (oval continua `a34f4cb9`).

| Peça | id | Tecla | Planta | Caminho |
|---|---|---|---|---|
| Loop, sai à esquerda | `loop` (`sentido: esquerda`) | K | avança 2, desloca 1 para a esquerda | 8,28 células |
| Loop, sai à direita | `loop` (`sentido: direita`) | L | avança 2, desloca 1 para a direita | 8,28 células |
| Rampa de salto | `salto` | J | reta de 4 | 4 células |

O `sentido` do loop entra no JSON e na identidade da pista (`PieceDef.Sided` = curva ou loop): loop à esquerda e à direita são pistas diferentes. Grupo "LOOP E SALTO" na paleta; ícones `icone-loop-esquerda`, `icone-loop-direita` e `icone-salto` (e os `icone4-`/`icone6-`), de `gen-texturas.js`.

### 42.1 Loop

Constantes em `PieceCatalog`: `LoopRadius = 1`, `LoopShift = 1` (células).

- **Forma** (`TrackMath.LoopAt(t)`): entrada reta de 1 célula, a volta em pé (raio 1, 2 células de altura) e saída reta de 1 célula. Durante a volta a pista desliza `LoopShift` para o lado, `lat = LoopShift · (φ − sen φ) / 2π` (sem quina nas pontas), para a saída passar ao lado da entrada. Na planta: `fwd = R + R·sen φ`; altura `R·(1 − cos φ)`.
- **Planta e encaixe:** `PoseAt` devolve a pose na planta (avanço e deslocamento, rumo constante). De ré (`EntryFor`, peças atrás da largada) o loop mantém o `dir`, ao contrário da curva.
- **Altura nas regras:** `Segment.ZAt` soma a altura da volta em níveis, então a checagem de sobreposição deixa passar pista por baixo do alto do loop (0,75 nível de folga, como numa ponte). Vizinhas da lista não são testadas entre si: uma curva logo antes ou depois do loop, para o lado do deslocamento, pode atravessar a volta sem aviso.
- **Malha** (`TrackPieceView.Point`): o deslocamento lateral é o da planta; a "altura sobre a superfície" (fenda, base) vai na direção do centro da volta `(−sen φ, cos φ)`, não para cima. O loop tem a face de baixo (o lado de fora da volta aparece). O v da textura anda pela distância do caminho.
- **Caminho** (`LanePath`): no loop a distância `s` é a do caminho em 3D (nas outras peças continua a da planta), o rumo é o da peça e `LanePoint.pitch` é o ângulo da volta (0–360°). O carrinho gira com `Euler(0, −rumo, 0) · Euler(0, 0, pitch)`, como já fazia na rampa.
- **Física:** gravidade ao longo do caminho com a mesma conta da rampa, `SlopeG · Scale · sen φ / LevelHeight` (`LoopG = SlopeG / LevelHeight = 10,67` por célula). O carrinho **cai** quando `v² / (R·Scale) + LoopG·Scale·cos φ < 0`: no topo precisa de `v ≥ 3,27` células/s. Também cai quem **para na parede** do loop (`v ≤ 0` com `φ > LoopStall = 10°`): sem isso a rampa vencia o motor, o carrinho ficava parado no trilho e o Recolocar não funcionava. Quem cai volta antes da peça, como no salto (`exitS = StartOf − (JumpBack − 0,4) · Scale`; o Recolocar tira mais 0,4), para pegar embalo.
- **Troca de trilho por tempo** (`RotateLanes`): se o ponto da volta no trilho novo cai dentro de um loop ou salto, o carrinho larga `JumpBack` células antes da peça. Teste (`italoop`, carrinho parado em cada ponto do loop, acelerador cheio): antes ficava preso com `v = 0` da subida até o topo; agora cai uma vez, volta 1,6 antes da peça e passa.
- **IA:** dentro do loop não deixa a velocidade cair abaixo de `LoopAi = 5`.

### 42.2 Rampa de salto

Constantes em `PieceCatalog`: `JumpLength = 4`, `JumpUp = 1`, `JumpGap = 1`, `JumpLip = 0,2`. Em `RaceSim`: `JumpG = 29`, `JumpHard = 5`, `JumpBack = 2`, `JumpAi = 7,5`.

- **Forma** (`PieceCatalog.JumpY`): rampa de 1 célula em parábola até 0,2 de altura (inclinação 0,4 na ponta), vão de 1 célula e rampa de pouso de 2 células, de 0,2 até o chão. A malha não tem triângulos no vão (`JumpGapAt`), tem tampas nas duas pontas dele e a base é maciça até a mesa.
- **Voo** (`RaceSim.AirStep`, `CarState.air/airY/airVy`): ao passar da ponta o carrinho sai com `airVy = v · 0,4`. No ar a velocidade na planta não muda (sem motor nem freio) e a altura cai com `JumpG · Scale`. O modo continua `OnSlot`: o carrinho segue o caminho na planta.
- **Pouso:** toca quando `airY ≤` altura da pista. O tranco `(v·inclinação − airVy) / (JumpHard·Scale)` entra **ao quadrado** na derrapagem, mas só até `JumpSlipMax = 0,6`: o pouso sozinho não capota (só quem já vinha derrapando). Cada ponto de tranco acima de `JumpSoft = 0,8` tira `JumpLoss = 1,2` da velocidade, até `JumpLossMax = 0,6` (60%). Antes o pouso forte capotava sempre, e de pé no fundo não havia como passar. Tocou no chão do vão, ou chegou na ponta da rampa de pouso mais de 0,03 abaixo dela: caiu, e volta `JumpBack` (2) células antes da peça, para pegar embalo.
- **IA:** não freia pelo salto (rápido, o carro voa e pousa no trilho; seção 105); só não chega na ponta abaixo de `JumpAi`. Com salto à vista ela não solta o botão: dosa o gatilho (`gas` 1% ou 100%). Soltar e apertar faz o acelerador recomeçar do zero e ela chegava devagar demais.
- **Cruzar pelo vão:** na sobreposição ficam de fora os pontos do vão e os da última meia célula de cada rampa. Uma reta, ou outro salto, pode cruzar o vão em ângulo reto pelo centro; 0,25 fora do centro já acusa. Dois saltos em cruz: os carrinhos **colidem no ar** (mesma altura). Um no ar e outro no chão só colidem se a diferença de altura for de 0,18 ou menos (`CollidePair`).
- **Online:** o snapshot ganhou a bandeira `ar` (bit 16) e, só quando ligada, `ay avy`. Em pista sem salto o formato é o mesmo, por isso `Format` continua 1.

### 42.3 Testes (`script eval`, sem cena)

Pista: largada, reta comprida, salto, reta comprida, loop, 2 retas compridas; `vmax 14`, 60 passos por segundo.

- **Geometria:** o loop termina 2 células à frente e 1 à direita; sem sobreposições.
- **Salto, acelerador fixo por 40 s** (velocidade na ponta → resultado):

  | Gatilho | v na ponta | Resultado | Derrapagem no pouso |
  |---|---|---|---|
  | 30% e 40% | 3,6 e 4,9 | cai no vão sempre | – |
  | 50% | 6,7 | passa | 0,18 |
  | 60% | 8,1 | passa | 0,61 |
  | 70% | 9,6 | passa | 0,95 |
  | 80% a 100% | 11,0 a 13,8 | capota no pouso | – |

  A faixa boa vai de cerca de 6 a 9,7 células/s. No loop, de 50% para cima, nenhuma queda.
- **Pouso que tira velocidade** (regra nova, pista só de retas com um salto, 40 s; a tabela acima é da regra antiga, em que o pouso forte capotava):

  | Gatilho | v na ponta | v depois do pouso | Derrapagem | Saídas |
  |---|---|---|---|---|
  | 40% | 4,9 | cai no vão | – | 23 |
  | 50% | 6,7 | 6,7 | 0,16 | 0 |
  | 60% | 8,2 | 8,2 | 0,59 | 0 |
  | 70% | 9,6 | 7,6 | 0,60 | 0 |
  | 80% | 11,0 | 7,7 | 0,60 | 0 |
  | 100% | 13,8 | 6,9 | 0,60 | 0 |
  | 100% com turbo | 17,0 | 6,8 | 0,60 | 0 |

  IA nas qualidades 1, 50 e 100, 120 s: 59 a 61 voltas, 0 saídas.
- **Loop:** soltando o acelerador a 60° (gatilho 60%), caiu a 131° com v = 2,86, do nível 2,24, e voltou em `s` = 14,00, o começo da peça.
- **IA, 120 s, pistas de 2, 4 e 6:** qualidade 100: 46 voltas, 0 saídas nas três. Qualidade 50: 44 a 46 voltas, 0 a 3 saídas. Qualidade 1: 42 a 43 voltas, 2 a 3 saídas. Velocidade na ponta entre 6,3 e 10,5.
- **Cruzamento:** salto × salto pelo vão 0 sobreposições; reta pelo centro do vão 0; reta 0,25 fora do centro 2; reta atravessando a rampa 3; reta ao lado (distância 1,0) 0.
- **JSON e identidade:** loop à direita `22f50ceb`, à esquerda `34b80c0e` (pista de teste), o `sentido` volta igual do JSON; oval `a34f4cb9`.
- **Snapshot:** carro no ar codificado e lido de volta (`ar`, `ay 0,31`, `avy −2,5`); o carro seguinte, no trilho, continua lido certo.
- **Malha:** conferida numa imagem renderizada no Editor (loop em hélice e salto com o vão).
- **Salto no alto** (oval com o salto na reta da largada, `TrackLayout.Build(…, z0)` com z0 = 0, 1 e 2, gatilho fixo por 40 s): fechada e 0 sobreposições nos três; resultado igual nos três níveis: 40% cai no vão, 50% passa (derrapagem 0,18), 60% e 70% passam (0,60), 90% capota no pouso. Quem cai no vão no alto sai do trilho e cai até a mesa, como qualquer saída de pista. A malha no alto não foi conferida em imagem.
- **Não testado:** corrida no Play com as câmeras (Perseguição e primeira pessoa dentro do loop), colisão no ar entre dois carrinhos, o snapshot `ar` entre host e visitante, e o loop atrás da largada.

### 42.4 Vão do salto

Com o salto selecionado, o painel da peça mostra **Vão: 1 célula · 2 células · 3 células** (`TrackBuilder.SetGap`, entra no desfazer). A rampa de subida (`JumpUp` 1) e a de pouso (`JumpLand` 2) não mudam: a peça cresce com o vão, 4, 5 ou 6 células, e continua na grade.

- **Peça:** `TrackPiece.vao` (1 a `PieceCatalog.MaxGap` = 3). `TrackPiece.Def` devolve `PieceCatalog.JumpOf(vao)`: três `PieceDef` com o mesmo id `salto`, cada um com `Gap`, `Lip` e `Length`. `JumpY`, `JumpSlope`, `JumpGapAt` e `JumpOpenAt` (a folga da sobreposição) viraram métodos do `PieceDef`. Na física, `LanePoint.def` traz a peça do ponto, e a decolagem e o pouso leem `Gap` e `Lip` dela.
- **Altura da ponta por vão** (`JumpLips`): **0,2 · 0,3 · 0,4**. Com 0,2 nos três, o vão 2 só passava com 70% do gatilho e o vão 3 não passava com nenhum (as curvas do oval seguram a velocidade abaixo de 10).
- **IA** (`JumpAi` por vão): **7,5 · 8,5 · 9** células/s na ponta.
- **JSON:** `vao` em cada peça (o salto grava o vão, as outras peças gravam 0). Sem o campo, o vão é 1, então as pistas antigas não mudam.
- **Identidade:** só o salto com vão maior que 1 acrescenta `:vao` (`salto:0:0:3`). Com vão 1 o texto é o mesmo de antes: oval `a34f4cb9`, e a pista largada + salto (vão 1) dá `5776bfde` com ou sem o campo.

- **Fechar sozinho (Q):** `TrackCloser.MovesOf` percorre o salto de 5 células como reta comprida + reta curtinha e o de 6 como reta comprida + reta curta. Antes, o salto que não tinha 4 ou 2 células virava uma reta curtinha só: a ponta calculada ficava 4 ou 5 células atrás da real e o Q não achava fechamento. Teste (o rascunho de quem achou o erro: salto, 2 cruzamentos, 2 curvas longas e uma reta comprida): vão 1, 2 e 3 fecham com 5, 6 e 5 peças, em 52 a 61 ms; antes, os vãos 2 e 3 desistiam depois de 20 s.
- **Salto na diagonal no Q:** o salto não estica na diagonal (`PieceDef.At`), mas o Q o percorria como reta comprida, que estica para 4·√2: a ponta calculada ficava ~1,2 célula em x e em y longe da real e o Q nunca fechava (nem via que a pista já estava fechada). Agora o salto tem movimento próprio no `Moves` (21 a 23, `JumpOf(1..3)`, fora da busca) e `MovesOf` usa `20 + vao`. Teste: o rascunho com salto a 225° (34 peças) mostra "A ponta já está na largada"; cortado em 17, 20 e 28 peças, fecha com 5 a 6 peças; largada + meia curva + salto de vão 1, 2 e 3 fecha.

**Testes** (`script eval`; oval com o salto na reta da largada e a reta de baixo esticada para fechar; gatilho fixo por 40 s, velocidade na ponta da rampa):

| Vão | Ponta | Menor velocidade que passa | Cai no vão |
|---|---|---|---|
| 1 | 0,2 | 6,1 (46%) | 5,6 ou menos |
| 2 | 0,3 | 7,3 (55%) | 6,7 ou menos |
| 3 | 0,4 | 7,6 (58%) | 7,0 ou menos |

Acima disso, todos passam até o limite das curvas (cerca de 10). A derrapagem no pouso chega no máximo a `JumpSlipMax` 0,6. Outros valores testados: vão 2 com 0,35 passa a 6,8; vão 3 com 0,5 passa a 7,0 e com 0,7 passa a 6,0. Com a IA (2 robôs, 120 s, `Random.InitState(7)`), nos três vãos e com as qualidades 60 e 100, ninguém saiu da pista (21 a 25 voltas). O JSON vai e volta com `vao` 3 (comprimento 6), e um JSON sem `vao` volta com 1 (comprimento 4). A malha e o painel não foram conferidos em imagem.

## 43. Pista de 8 carros

Quarto tipo de pista, na mesma ideia das de 4 e 6 (seções 25 e 31): **mesmas peças e ids**, geometria em células igual e a célula valendo **4 no mundo**. Numa pista de 8 correm de 1 a 8 carros (trilho vazio, seção 27). Branch `pista-8-carros`.

### 43.1 Medidas

| | 6 | **8** |
|---|---|---|
| 1 célula no mundo (`TrackMath.Scale`) | 3 | **4** |
| Trilhos, em células (`TrackMath.Lanes8`) | ±1/12 · ±1/4 · ±5/12 | **±1/16 · ±3/16 · ±5/16 · ±7/16** |
| Trilhos, no mundo | ±0,25 · ±0,75 · ±1,25 | **±0,25 · ±0,75 · ±1,25 · ±1,75** |
| Raio no centro, no mundo | 7,5 | **10** |

O espaço entre trilhos continua **0,5 no mundo**. `TrackMath.Faixas(f)` aceita 2, 4, 6 e 8 (qualquer outro valor vira 2). No JSON: `"faixas": 8`. Identidade dos recordes com prefixo `f8|` (`Champ.TrackHash` agora monta `f{faixas}|` para 4, 6 e 8, o que dá os mesmos textos de antes para 4 e 6): oval de 8 = `910b09a1`, 8 com ponte de 8 = `2885aa6e`. As de 2, 4 e 6 não mudaram (oval 2 = `a34f4cb9`, oval 6 = `265259f3`, 8 com ponte 6 = `27ae435c`).

`RaceSim.MaxCars = 8` (`present` com 8 posições, `aiSkill`, `paths`, `pairContact`). `RaceSettings.FixSlots` aproveita os 6 lugares salvos antes e acrescenta 2 robôs. Recordes por trilho `lane7` e `lane8` em `TrackRecords`. `Champ.MaxPilots` já era 8.

### 43.2 Arte

`ferramentas/gen-texturas.js`: o bloco da pista de 6 virou `widePack(n, carros)`, chamado com 6 e com 8. Trilhos a cada `1/n` célula e as medidas da de 4 vezes `R = 4/n` (2/3 na de 6, 1/2 na de 8). Saem `pista8-*`, `icone8-*` e os carrinhos **laranja** (`#F0781E`, trilho 7) e **rosa** (`#E04896`, trilho 8); dígitos 7 e 8 na largada. A de 6 sai igual (só o losango do cruzamento curto mudou um pixel de raio: `.3·R` em vez de `.2`). `TrackTheme.art8` / `cars78` / `Has8`; `Guard`, `Support`, `Board` e `Surface` escolhem por `Art(faixas)`. O menu **Atualizar materiais e ícones** cria os materiais `Pista8 *`, `Mureta8`, `Pilar8`, `Mesa8`, `Carrinho Laranja` e `Carrinho Rosa`. Malha (`TrackPieceView`): zebra e muro das largas em `0,5 − 0,28/n`, `0,5 − 0,1/n` e `0,5 − 0,08/n` (os mesmos números da de 6 quando n = 6).

### 43.3 Interface

- Botão **8 trilhos** no construtor (TAMANHO DA PISTA), na corrida livre, no campeonato e no lobby online. Adaptar (seção 32) aceita "(8 carros)" no nome.
- Corrida: até 8 carros; os humanos do 5º ao 8º jogam só de controle. Painéis e fichas `.pads--8` / `.hud--8` (mais apertados que os de 6), bateria do campeonato `.vs--8`. Cores USS `--trilho-g` e `--trilho-h`.
- Câmera: `maxSize` 110 (a pista é 4× maior). Arrays da câmera agora usam `RaceSim.MaxCars`.
- Online: servidor aceita `faixas` 8 nas etapas e nas sugestões; a Steam já passava por `TrackMath.Faixas`.

### 43.4 Testes

`script eval`, robôs de qualidade 100, 4 voltas, sem turbo, `Random.InitState(7)`, JSON ida e volta:

| Pista | Trilhos (células) | Resultado |
|---|---|---|
| Oval, 8 | 38,31 · 37,53 · 36,74 · 35,95 · 35,17 · 34,38 · 33,60 · 32,81 | 8 carros terminam, 17,9 a 16,7 s, 0 saídas |
| 8 com ponte, 8 | — | 8 carros terminam, 21,2 a 22,8 s, 0 saídas |
| Oval, 6 (conferência) | — | 18,1 a 16,8 s, igual à física de antes |

- Rodízio: 5 pilotos em 8 trilhos = 8 baterias; por tempo, 8 em 8 = 1 grupo. `Faixas(7)` = 2.
- Servidor: `npm test` (etapas com 6, 5 e 8 → 6, 2, 8).

### 43.5 O que falta

Ver na tela a pista de 8 (construtor e corrida com 8 carros, os 8 painéis e fichas) e jogar com mais de 4 humanos em controles.

## 44. Dois jogadores no mesmo computador no online (protocolo 3)

No lobby online, o botão **+ Jogador 2 neste computador** (seção PILOTOS) põe na sala mais um piloto que joga na mesma máquina, tanto do host quanto de um visitante. Ele entra com o mesmo nome (na Steam, o nome da conta) seguido de " 2", ganha a primeira cor livre (a linha **COR DO JOGADOR 2** troca a cor dele) e fica pronto junto com o dono. **Tirar o jogador 2** o remove. Só dá para mexer nisso no lobby: no meio do campeonato o servidor responde `andamento`.

### 44.1 Identidade

| | Dono | Jogador 2 |
|---|---|---|
| id | `<id>` | `<id>#2` (`NetGuest.Id`; `NetGuest.Is` procura o sufixo) |
| nome | `<nome>` | `<nome até 18> 2` (`NetGuest.Name`; no servidor, `slice(0, 18) + ' 2'`) |
| uid (melhor pessoal) | `<uid>` / `steam:<SteamID>` | `<uid>:2` / `steam:<SteamID>#2` |

Ele conta como piloto em tudo: limite de 8 da sala, "precisa de 2 pilotos" (host + jogador 2 já bastam para largar), rodízio, tabela e recordes. Na lista da sala ele aparece logo depois do dono.

### 44.2 Protocolo (3)

`OnlineClient.Protocol` e `PROTOCOL` do servidor passaram para 3 (cliente 2 é recusado).

| Mensagem | Novo campo | O quê |
|---|---|---|
| `guest` (cliente → servidor) | `on` | liga ou tira o jogador 2 |
| `color` | `g` | a cor é a do jogador 2 |
| `in` | `g` | o botão é do jogador 2: o servidor (ou o `SteamTransport` do host) entrega ao host com `from = <id>#2` |

- **Servidor Node:** o jogador 2 é `c.guest` da conexão (`makeGuest`), e `pilots(r)` achata conexões e jogadores 2 para a sala, as cores, os nomes e os lugares. Ele sai junto com a conexão; numa queda no meio do campeonato, o lugar dele (`seats` com `<uid>:2`) volta junto com o do dono.
- **Steam:** os dados do membro `g2` (`"1"` = tem) e `g2c` (a cor). O `BuildRoom` acrescenta o jogador 2 depois do membro; o `started` só vai para SteamIDs de verdade (sem `#2`). Ao entrar ou criar sala, `g2` volta a `"0"`.

### 44.3 Corrida

`RaceController.OnlineRace.cs`: `LocalId(0|1)`, `LocalOf(id)`, `TwoLocal` (o jogador 2 está no campeonato).

- **Controles:** sozinho, continua valendo qualquer conjunto de teclas e qualquer controle. Com o jogador 2, o dono usa o 1º conjunto (A · S · Espaço · D) e o 1º controle, e o jogador 2 o 2º conjunto e o 2º controle (`LocalInput`, `LocalReslotPressed`). As dicas e os painéis mostram as teclas de cada um.
- **Visitante:** manda um `in` por jogador (`SendHeld(j, …)`, `SendIn(j)`; o estado enviado, o contador de recolocar e o `inAcc` são por jogador) e prevê os dois carrinhos: `NetSync.Apply(snap, sim, lane, ownHist, lane2, ownHist2)`. A latência sai do eco do carro do dono (ou do jogador 2, se só ele corre na bateria).
- **Host:** aplica os dois trilhos locais direto no `RaceSim`; os outros vêm do `in` como antes.
- **Painéis e câmera:** aparecem os painéis dos dois carrinhos daqui (`IsLocalLane`). Com os dois na bateria, a câmera enquadra os dois (`CamFocusCar` = −1); senão, segue o daqui.
- **Tela dividida:** com a opção ligada (menu Câmera, que no online aparece só com o jogador 2) e os dois daqui na mesma bateria, `UpdateSplit` faz 2 quadros: o dono em cima e o jogador 2 embaixo, cada um com o seu painel. Se só um dos dois corre, a tela fica inteira.

### 44.4 Testes

- `cd servidor && npm test`: 8 casos novos (nome + " 2", id `#2`, uid `:2`, cor própria e recusa de cor usada, pronto junto com o dono e já pronto o do host, largada com 4 pilotos de 2 computadores, `in` com `g` chega como `<id>#2`, não tira no meio, volta junto depois de uma queda, tirar). Tudo certo.
- `SteamTransportTest.Run()` (mundo falso): 5 casos novos (entra logo depois do dono com nome e cor, não pega a cor de outro nem a do dono, troca de cor, tirar, `in` com `g`). As 91 linhas passam.
- `OnlineSmokeTest.Run()` contra o servidor (protocolo 3): passa.
- Não testado na tela: jogar uma corrida de verdade com dois jogadores no mesmo computador.

## 45. Largada no alto, sorteio das baterias e o HUD do campeonato

Pedidos depois de jogar com amigos (online).

### 45.1 Largada no alto

Com a largada selecionada no construtor, **Subir** e **Descer** (no painel da peça) mudam o nível dela de 0 (chão) a `TrackMath.MaxLevel` (8; era 2 até 13/11/2026, a pedido dos jogadores. As rampas também param em 8. Teste: largada no chão + 10 retas compridas subindo dão os níveis 0 1 2 3 4 5 6 7 8 8 8). A pista inteira vai junto: as rampas sobem e descem a partir do nível da largada, e as peças de trás ficam no nível dela.

- **JSON:** `largada.nivel` (sem o campo: 0, as pistas antigas não mudam). `TrackSave.StartZ` lê; `TrackSave.From(…, startZ)` grava. `TrackBuilder.StartZ` / `MoveStartLevel(±1)` (entra no desfazer); pista nova volta ao chão.
- **Montagem:** `TrackLayout.Build(origin, pieces, tail, z0)` começa em `z0`; as peças de trás têm `zIn = zOut = z0`. `Analyze` fecha quando a ponta chega no nível da largada (`endZ == segs[0].zIn`). Todos os `Build` a partir de um `TrackSave` passam `save.StartZ`.
- **Fechar sozinho (Q):** `TrackCloser.Start(…, z0)`; `ToPieces` recebe `endZ − z0` e põe rampas que descem (ponta acima) ou sobem (ponta abaixo). A poda pelos obstáculos só vale com tudo no chão.
- **Identidade:** o texto do hash começa com `largada:0:{nivel}`. No chão continua `largada:0:0`: oval = `a34f4cb9`, 8 com ponte = `81546106`.

### 45.2 Posição de largada sorteada (campeonato)

`Champ.MakeHeats(…, seed)`: em cada etapa, a posição no rodízio (`slot`, uma permutação de 0…H−1; ≥ pilotos = trilho vazio) e a ordem das baterias são sorteadas. A bateria k põe no trilho l o piloto `slot[(k + l) mod H]`, então cada piloto continua correndo uma vez em cada trilho. Por tempo, os pilotos são embaralhados antes de dividir os grupos e os trilhos de cada bateria também. Sem seed (null), a ordem do cadastro (o rodízio de antes).

- **Offline:** `ChampBegin` passa `Random.Range(1, int.MaxValue)`.
- **Online:** o host manda `sorteio` no `start`; o servidor (`servidor.js`) e o `SteamTransport` repassam em `rules.sorteio` do `started`, e cada um monta as mesmas baterias. O `sync` (voltar de uma queda) leva as mesmas regras. Servidor antigo: chega 0, todos sorteiam igual com seed 0 (continua igual para todos).

### 45.3 HUD do campeonato

- **Fim da bateria:** embaixo do resultado (`DrawResult`), `DrawChampStandings` mostra a tabela geral como fica com esta bateria (o resultado do `RaceSim` entra em `heat.res` só para a conta e volta) e, para cada piloto, a posição na etapa (voltas e tempo, ou distância por tempo; com a etapa encerrada, os pontos que ela deu). Os pontos da etapa só entram na tabela quando ela termina.
- **Começo da bateria:** o cartão de recordes (seção 39) já aparece com a corrida parada, antes do 3, 2, 1 (no online, até o host largar ou os 10 s do `AutoStart`, com a barra da largada).
- **Troca de trilho (por tempo):** embaixo de "TROCA DE TRILHO" e no 3, 2, 1 da manche seguinte, `DrawGaps` lista a ordem, as voltas de cada um (`Dist`) e a distância para o líder e para o da frente, em voltas. Estilos `cd-list`, `res-row--small`, `res-head` em `Construtor.uss`.

### 45.4 Testes

- `dotnet build` de `Assembly-CSharp` e `Assembly-CSharp-Editor`: sem erros. `cd servidor && npm test`: tudo certo.
- Falta ver na Unity (o Editor estava fechado): largada no nível 1 e 2 com Q, a tela da troca de trilho e a tabela no fim da bateria.

## 46. Bolhas do carrinho (parte visual do ajuste do carro)

Primeira parte do ajuste do carro (motor, bolha e pneu): só o **3D das três bolhas**. A física do ajuste está na seção 47. A bolha vem do ajuste do carro: o `RaceController` chama `CarView.SetBody((CarBody)sim.setup[k].bolha)` a cada quadro (não faz nada se já for a mesma).

### 46.1 As três bolhas (`CarBody`, em `View/CarView.cs`)

`enum CarBody { Padrao, Asa, Lisa }`: o número vai para o JSON, com 0 = padrão. Cada classe tem um traço na silhueta para dar para ler de longe:

| Bolha | Silhueta | Peças |
|---|---|---|
| **Padrão** | o carrinho de antes, sem mudança | cubos (seção 28.3) |
| **Asa** | cunha baixa, rodas descobertas, lâmina larga na frente, aerofólio alto (y = 0,215) com aletas na cor do carro | casco e cabine de perfil; tomada de ar, lâmina, aerofólio, aletas, apoios e eixos em cubos |
| **Lisa** | gota fechada com as rodas embutidas (aparecem só nos cantos), sem aerofólio, barbatana na traseira e saia na segunda cor | casco, cabine e barbatana de perfil; saia em cubo |

Igual nas três: caixa da física (0,60 × 0,32), frente em +X, chão em y = 0, rodas em x = ±0,185 com raio 0,05, e as duas cores (`SetColors`). As rodas ficam em z = ±0,145; na Lisa, em ±0,115, para dentro do casco.

### 46.2 Peça de perfil (`Shape`)

`Shape(nome, material, pontos…)`: o contorno lateral (x, y) estendido para os dois lados. O **z de cada ponto é a meia largura** da peça ali, então a carroceria afina no bico e na traseira. O meio de cada lateral fica na maior largura (lateral abaulada). Regras:

- O contorno tem que ser **convexo** (as faces saem em leque).
- `Face` vira o triângulo para o lado de fora sozinha (compara a normal com a direção pedida), então a ordem dos pontos tanto faz. Cada face tem vértices próprios: quinas vivas, como o resto do jogo.
- As malhas ficam num cache estático por `bolha/nome`; os 8 carrinhos dividem as mesmas.

### 46.3 Modelo importado no lugar

`TrackTheme.carModels` (índice = `CarBody`). Com um modelo no índice da bolha, `CarView.UseModel` usa ele em vez das peças por código. O modelo tem que seguir:

- frente em +X, chão em y = 0, dentro da caixa de 0,60 × 0,32;
- materiais com nome começando por `Carroceria`, `Detalhe` e `Escuro` recebem a cor principal, a segunda cor e o escuro; os outros ficam como vieram;
- até 4 objetos com nome começando por `Roda` giram no eixo Z deles;
- objetos `Cabine` e `Teto` somem na câmera em primeira pessoa.

### 46.4 Testes

Play mode, quatro `CarView` criados por `script eval` lado a lado (Padrão, Asa, Lisa e um modelo falso de cubos em `carModels`), capturas de frente e de trás:

- Renderizadores: Padrão 19, Asa 19, Lisa 12, modelo falso 5.
- As três silhuetas aparecem diferentes (`docs/previa-bolhas.png`); as faces das peças de perfil olham para fora (sem buraco dos dois lados); as cores do carrinho entram nas três.
- Modelo falso: o material `Carroceria teste` pegou a cor do carrinho e as quatro `Roda…` giraram com `Tick`.
- Bolhas numa corrida: testado na seção 47.6. Não testado: a câmera em primeira pessoa com Asa e Lisa.

## 47. Ajuste do carro: física por carro e calibração

> **Mudou na seção 52:** agora são quatro peças (motor, pneu, bolha e chassi), com outra física para o pneu e a bolha e números novos. O que segue nesta seção é a primeira versão (três peças), guardada como histórico; a calibração e o cartão "Carro" atuais estão na 52.

Cada carro tem três peças, e cada uma **troca uma coisa por outra** (não existe peça melhor). A corrida livre (aba Corrida) já escolhe o ajuste de cada carro (seção 47.5); o campeonato, os recordes e o online ainda correm com o padrão.

### 47.1 As três peças (`CarSetup`, em `Race/RaceSim.cs`)

`RaceSim.setup[k]` é o ajuste do carro `k` (fica com o carro na troca de trilho da corrida por tempo). `CarSetup` é uma struct de três inteiros, **0 = padrão** (bom para o `JsonUtility`: arquivo antigo sem o campo vira padrão).

| Peça | 0 | 1 | 2 |
|---|---|---|---|
| `motor` | padrão | **curto**: aceleração +12%, final −1,25% | **longo**: aceleração −12%, final +1,25% |
| `bolha` (`CarBody`) | padrão | **asa**: aderência +1,5%, final −1% | **lisa**: aderência −1,5%, final +1% |
| `pneu` | médio | **macio**: aderência +5%, derrapagem enche 20% mais rápido | **duro**: aderência −5%, derrapagem enche 20% mais devagar |

Constantes: `MotorAccel 0.12`, `MotorTop 0.0125`, `BodyGrip 0.015`, `BodyTop 0.01`, `TireGrip 0.05`, `TireSlip 0.2` (estáticas, não `const`, para a calibração variar).

### 47.2 Onde entra no passo

Quatro multiplicadores por carro, todos 1 no padrão:

| Multiplicador | Conta | Onde |
|---|---|---|
| `Top` | (1 ± `MotorTop`) × (1 ± `BodyTop`) | `top = vmax × S × Top`; o turbo multiplica por cima; a IA liga o turbo acima de `vmax × S × Top × 1,25` |
| `Accel` | 1 ± `MotorAccel` | `Accel × su.Accel × (T × top − v)` e o acelerador sobe em `ramp / su.Accel` segundos (`hold × su.Accel / ramp`) |
| `Grip` | (1 ± `BodyGrip`) × (1 ± `TireGrip`) | `ratio = v² × k / (grip × S × Grip × q.grip)`; a IA calcula o limite da curva com a mesma conta |
| `Slip` | 1 ± `TireSlip` | `(ratio − 1) × SlipGain × Slip × dt` (só o quanto enche; `SlipDecay` não muda) |

Freio, rampa, loop, salto e colisão não mudam. Multiplicar por 1 não altera um `float`, então **com tudo em 0 a física é bit a bit a de antes**.

### 47.3 Calibração (`Editor/SetupCalib.cs`)

`script eval --timeout 270 'return Autorama.SetupCalib.Run(0, 2);'` (e `Run(3, 5)`): as 27 combinações em seis pistas de 2 trilhos. `Sens(0, 5)` liga um número de cada vez para ver quanto ele vale sozinho.

- **Pistas:** Oval e 8 com ponte (os exemplos), Retas longas (3 retas compridas e 180° de cada lado), a mesma com curvas inclinadas, Quadrado (quatro curvas de 90° com reta curta entre elas) e Oval curto (dois 180° com reta de 2).
- **Piloto de teste:** não é a IA do jogo, que freia pelo limite da curva e não usa a folga da derrapagem. A cada passo ele procura (6 bisseções) o maior acelerador de 2% a 100% com que ainda dá para frear depois sem passar da folga, testando numa segunda `RaceSim` com o estado copiado (0,8 s à frente). Freia com o gatilho no mínimo, sem soltar.
- **Medida:** 4 voltas, vale o tempo das 3 lançadas, somando os dois trilhos; o melhor entre três tentativas (folga de derrapagem 0,85, 0,92 e 0,98). Sem isso o ruído do piloto passava de 5%.

Metas: melhor ajuste a cerca de 2% do padrão, e nenhuma opção ganhando em todas as pistas.

Resultado com os valores da 47.1 (média das 9 combinações com a opção contra a média geral; negativo = mais rápido):

| Pista | Padrão (s) | Melhor | Pior | Motor curto / longo | Bolha asa / lisa | Pneu macio / duro |
|---|---|---|---|---|---|---|
| Oval | 20,300 | curto/asa/macio −1,15% | longo/lisa/médio +0,99% | −0,26 / +0,32 | −0,51 / +0,53 | −0,18 / −0,03 |
| 8 com ponte | 24,666 | longo/lisa −2,30% | curto/asa +2,30% | +1,27 / −1,28 | +1,02 / −1,03 | 0 / 0 |
| Retas longas | 22,200 | padrão 0,00% | longo/padrão/duro +0,90% | −0,08 / +0,14 | −0,03 / +0,07 | −0,05 / 0,00 |
| Retas longas inclinada | 19,233 | longo/asa/duro −1,56% | curto/asa/macio +1,47% | +0,58 / −0,56 | +0,33 / −0,33 | +0,21 / −0,50 |
| Quadrado | 13,450 | curto/asa/duro −1,98% | longo/lisa/macio +1,49% | −0,20 / +0,20 | −0,63 / +0,64 | +0,51 / −0,79 |
| Oval curto | 11,950 | curto/asa/macio −2,09% | longo/lisa/médio +1,12% | −0,32 / +0,35 | −0,57 / +0,60 | −0,65 / +0,46 |

- Motor: curto ganha nas pistas travadas, longo nas rápidas. Bolha: asa nas travadas, lisa nas rápidas. Pneu: macio nas curvas longas (Oval curto), duro nas de 90° (Quadrado) e na inclinada.
- O 8 com ponte é o caso extremo: o carro anda no fundo a volta inteira, então só a velocidade final conta (2,3%).
- O padrão não fica a menos de 1% do melhor: fica entre 0% e 2,3%.
- **Como chegamos aqui.** O primeiro chute (motor 12%/4%, bolha 6%/3%, pneu 8%/20%) dava de −6% a +7% e o macio ganhava em todas as pistas. `Sens` mostrou que 1% de aderência vale cerca de 0,4% de volta nas pistas travadas, 1% de final vale de 0,1% (travadas) a 1% (8 com ponte), 1% de aceleração vale no máximo 0,07%, e 1% a mais de derrapagem custa de 0,05% a 0,13%.

### 47.4 Testes

`script eval`, robôs de qualidade 100, 5 voltas, colisão e turbo ligados, `Random.InitState(7)`, todos com o ajuste padrão:

- Oval: 21,93317 · 20,88319 s. 8 com ponte: 27,16642 (os dois). Oval de 4 carros: 22,33316 · 21,69984 · 21,43318 · 20,86652. Nenhuma saída. São os números das seções 25.5b e 25.7: **o padrão não mudou**.
- Robôs com ajuste no Oval (sem colisão nem turbo): curto/asa/macio 21,350 s e longo/lisa/duro 21,717 s, sem saída. A IA usa a aderência do carro dela, mas não aproveita a folga do pneu duro.

### 47.5 Corrida livre: cartão "Carro" e painel

- **Onde fica guardado:** `PilotSlot.carro` (um `CarSetup` por lugar do grid, junto de gente/robô e da qualidade), nos ajustes da corrida (`PlayerPrefs`, `autorama.corrida`). Ajustes antigos, sem o campo, abrem com o padrão; `FixSlots` prende cada peça em 0–2 (`CarSetup.Clamped`).
- **Quem aplica:** `SetBot` copia `sl.carro` para `sim.setup[k]` (trilho vazio: padrão). Vale para gente e para robô. Saindo da aba Corrida (construtor, campeonato, online), `sim.setup` é zerado junto com `aiSkill`.
- **Cartão do piloto (aba Corrida, PILOTOS):** botão `Carro: curto · asa · macio ▸` (`CarSetup.Resumo`: só as peças fora do padrão, ou "padrão"). Abre o cartão dentro do cartão do piloto (`openCar`, um por vez). Durante a prova os cliques não mudam nada.
- **Cartão "Carro"** (`DrawCarCard(parent, ajuste, change)`, pronto para as outras telas): três linhas de três botões (Motor: Curto · Padrão · Longo; Bolha: Asa · Padrão · Lisa; Pneu: Macio · Médio · Duro), quatro barras a partir do meio (verde = mais, laranja = menos) e uma linha com o limite da curva plana para este carro nesta pista, ao lado da meia aceleração.

| Barra | Conta | Meia barra cheia em |
|---|---|---|
| Final | `Top` | ±2,5% |
| Aceleração | `Accel` | ±15% |
| Aderência | `Grip` | ±7% |
| Tolerância | `1 / Slip` (tempo que a derrapagem leva para encher) | ±25% |

- **Painel do jogador:** o resumo do ajuste em letra pequena ao lado do nome, só com até 4 trilhos (nos painéis de 6 e 8 não cabe). A barra de velocidade usa a final do próprio carro (`vmax × S × Top`).
- **Carrinho:** a bolha do ajuste troca a carroceria 3D (seção 46).
- Estilos em `Construtor.uss`: `pcard-car`, `car-card`, `car-row`, `car-stat`, `car-bar`, `car-fill`, `car-fill--menos`, `car-mid`, `car-stat-val`.

### 47.6 Teste da corrida livre

Play mode, pista do construtor, 2 trilhos, carro 1 curto/asa/macio e carro 2 longo/lisa/duro (`docs/previa-ajuste-carro.png`):

- O cartão mostra as três peças marcadas e as barras: Final −2,2%, Aceleração +12%, Aderência +6,6%, Tolerância −16,7%; curva plana até 61% (dentro) e 67% (fora) da final do carro.
- `sim.setup`: `Top` 0,977625 no carro 1 e `Grip` 0,93575 no carro 2. Os painéis mostram "curto · asa · macio" e "longo · lisa · duro".
- Os carrinhos aparecem com a asa (vermelho) e a lisa (azul).
- Dois robôs de qualidade 90, 420 quadros de prova: na reta, 13,68 cél/s no carro 1 (final 13,69) e 14,20 no carro 2 (final 14,32); nenhuma saída.
- Não testado: gente pilotando, pistas de 4, 6 e 8 trilhos com o cartão aberto, e o ajuste salvo entre duas aberturas do jogo.

### 47.7 O que falta

Ícones no lugar do texto do resumo, o ajuste no minimapa (aba Pilotos) e no resultado, regra do host "livre · todos iguais". Campeonato e online: seção 48.

## 48. Ajuste do carro no campeonato, faixa do pneu e som do motor

O campeonato (offline e online) passa a correr com o ajuste do carro (seção 47). Antes da **primeira bateria de cada etapa** cada piloto escolhe motor, bolha e pneu, e o ajuste vale a etapa inteira. O código fica em `Race/RaceController.CarPick.cs`.

### 48.1 Dados

- `Pilot.carro` (`CarSetup`): o ajuste do piloto. No campeonato é o da etapa em andamento e vira o ponto de partida da etapa seguinte. Pilotos do cadastro levam o seu para o campeonato na cópia.
- `Championship.carStage` (padrão −1): a última etapa com a escolha fechada. A escolha está **aberta** quando a bateria da vez é de uma etapa `s > carStage` e a corrida está parada (`CarPickOpen`). Campeonato antigo, sem o campo, abre a escolha na etapa em que está.
- `UseChampTrack` e `ApplyChampCars` copiam `pl[k].carro` para `sim.setup[k]` (física, bolha, pneu e som). Durante a escolha o carro no grid já mostra o que foi escolhido.
- **Recordes:** continuam no nome do piloto e não guardam o ajuste: qualquer carro vale. A volta com turbo continua não valendo.

### 48.2 A tela de escolha

No banner do meio da mesa (`carPick`, dentro de `banner`), no lugar do cartão de recordes: título "Escolha do carro · etapa N: pista", um cartão por piloto que escolhe aqui (o `DrawCarCard` da seção 47.5 sem a linha da curva, com o resumo e o botão **Pronto**) e uma lista dos outros (robô / pronto / escolhendo / saiu). Mudar uma peça tira o "pronto". Largar fica bloqueado (`ChampStart`, `OnlineStart`) enquanto a escolha está aberta. Com a escolha aberta, a nota da pista (`rateBox`, seção 83) e os painéis dos jogadores (`padsBox`) ficam escondidos, e a lista dos outros vira uma grade de linhas de 280 px (até 860 px de largura), para o cartão não ser empurrado para fora da tela com 8 pilotos.

- **Offline:** cartões para todos os pilotos de gente. Fecha quando todos ficam prontos; **Enter** (ou Start do controle) deixa todos prontos com o que está escolhido. Grava em `campeonatos.json` a cada clique.
- **Robôs:** `AiCar(pista)` pela fração do comprimento em curva (curva de 90° = 2,5 × π/2 células, 45° = metade; retas 1, 2 ou 4): **≥ 45%** curto · asa · macio · pesado; menos, longo · lisa · duro · pesado (regra da seção 52.5).
- **Online:** cartões só para os jogadores deste computador (eu e o jogador 2). O host fecha quando todos os pilotos na sala ficam prontos, pelo botão "Fechar a escolha", pelo Enter ou sozinho depois de **`CarPickWait` = 45 s** (quem não confirmou corre com o que estiver escolhido). Depois de fechar, a largada automática (`AutoStart`, 10 s) conta de novo, com a barra da largada no cartão; outro Enter do host larga na hora.
- Estilos em `Construtor.uss`: `car-pick`, `pick-grid`, `pick-card`, `pick-card--ok`, `pick-head`, `pick-name`, `pick-sum`, `pick-ok`, `pick-others`, `pick-foot`.

### 48.3 Rede

- **Código do ajuste** (protocolo 4, seção 52.6): `CarCode = 1 + motor × 27 + bolha × 9 + pneu × 3 + chassi`, mais 81 se o piloto confirmou (1 a 162). 0 = não é escolha. Na primeira versão era `1 + motor × 9 + bolha × 3 + pneu`, mais 27 (1 a 54).
- **Visitante → host:** um `in` com `car` e `cs` (a etapa). O host trata como escolha e não como botão (não mexe no acelerador). O visitante repete a cada 1 s enquanto a escolha está aberta (o host pode ter mudado). O servidor repassa `car` (preso em 0–54) e `cs` (0–`MAX_STAGES`); na Steam o `in` já vai inteiro.
- **Host → todos:** `ev` com `k = "cars"`, `hi = carStage` e `cars` (um código por piloto, na ordem dos pilotos), a cada mudança e a cada 1 s. O `ev sync` leva os mesmos `hi` e `cars`. Com a escolha aberta, o visitante mantém a própria escolha; fechada, vale a do host.
- **Host novo** (`OnlineTakeOver`): o prazo de 45 s recomeça; quem já estava pronto continua (os visitantes guardam o "pronto" de todos).

### 48.4 Faixa do pneu (`CarView.SetTire`)

Um anel na cor do tipo no flanco de fora de cada roda: disco `Faixa do pneu` (Ø 0,096) com o `Miolo do pneu` escuro (Ø 0,056) por cima, encostados no flanco (y = ±0,0285 no eixo da roda). O Y local da roda (`Euler(90, 0, 0)`) aponta para +Z do carro, então o lado de fora é +Y nas rodas de z > 0 e −Y nas de z < 0. A primeira versão tinha o sinal trocado e o anel ficava escondido no lado de dentro; a calota tinha o mesmo erro e foi corrigida junto. Cores: **médio amarelo** `#F5C21B`, **macio vermelho** `#E53935`, **duro branco** `#F2F2EC`. Um material por carrinho (`tireMat`), trocado só quando o pneu muda. Modelo importado: materiais com nome começando por `Pneu` recebem essa cor.

### 48.5 Som de cada motor (`RaceController.Audio.cs`)

`MotorOf(k)`: motor padrão toca o som escolhido nas Opções (como antes); os outros dois têm som próprio, gerado como os demais:

| Motor | Som | Tom parado → no fundo | Volume |
|---|---|---|---|
| Curto | dente de serra de 250 Hz (7 harmônicos), mais uma nota de 1.750 Hz e chiado | 0,8 → 2,9 | 0,7 |
| Longo | dente de serra de 90 Hz (8 harmônicos), mais 45 Hz e 181 Hz | 0,5 → 2,2 | 1,05 |

O tom segue a velocidade sobre a final do próprio carro (`vmax × S × Top`).

### 48.6 Testes

- Compila sem erros. `npm test` do servidor: tudo certo, com o teste novo "a escolha do carro (car, cs) chega ao host, presa nos limites" (41 passa igual; 99 vira 54; −3 vira 0; sem o campo, 0).
- `OnlineSmokeTest` contra o servidor: todos ok (nada da corrida online mudou).
- `script eval`: `CarCode`/`CarOf` vão e voltam nos 27 ajustes × pronto/não (0 erros). `AiCar` nas 15 pistas da biblioteca: 6 de curva (curto · asa · macio) e 9 de reta (longo · lisa · macio).
- Não testado em Play: a tela de escolha (offline e online com duas instâncias), a faixa do pneu na tela e os sons novos.

## 49. Reta na diagonal (pista na grade)

**Problema.** A curva de 90° (raio 2,5) anda 2,5 células em cada eixo e devolve a pista ao meio da célula. Já a meia-curva de 45° deixa a ponta na diagonal, e uma reta de 1, 2 ou 4 células ali anda L/√2 em x e em y, que não é inteiro. Na segunda meia-curva a pista sai da grade nos dois eixos.

**Correção.** Na diagonal (rumo a 45° ± 1° de um eixo), a reta e o cruzamento ficam √2 vezes mais compridos (`PieceDef.At(heading)` em `Pieces.cs`, com a cópia guardada em `diag`). Assim a reta curta anda 2 × 2 células, a comprida 4 × 4 e a curtinha 1 × 1. A troca acontece onde o `Segment` é montado: `TrackLayout.Build` (para frente e de ré), a peça fantasma do `TrackBuilder` e as tabelas do `TrackCloser`. O resto (malha, `RaceSim`, comprimento dos trilhos) já lê `s.def`. Loop, salto e largada não mudam.

- Ids e identidade da pista não mudam. Pistas salvas com reta na diagonal mudam de forma (a reta cresce).
- Um S de meias-curvas (45° para um lado e 45° para o outro) deslocava 3,536 × 1,464 células e tirava a pista da grade. Resolvido pela meia-curva que se ajusta (seção 51).

**Teste** (`script eval`, origem (0; 0,5) rumo 0, tudo para a direita):
- meia-curva, reta-curta, meia-curva → (4,5; −4), rumo 270;
- meia-curva, reta-comprida, reta-curtinha, cruzamento, meia-curva → (11,5; −11), rumo 270;
- curva-longa, reta-curta → (2,5; −4), igual a antes.
- Não testado em Play: a malha da reta comprida na diagonal e o fechar circuito com retas diagonais.

## 50. Curva em C (180°)

### 50.1 A peça

Id `curva-c`, com `sentido` (esquerda ou direita), como as outras curvas. Vira 180° num raio de **0,5 célula** no eixo
(`PieceCatalog.HairpinRadius`; `PieceDef.Radius` agora vem de cada peça, e as outras curvas continuam em 2,5). A saída
fica na fileira do lado, 1 célula para o lado e no mesmo ponto da entrada, com o rumo invertido. Ocupa 1 × 2 células.

- Trilhos na pista de 2: raio 0,25 (dentro, 0,785 de comprimento) e 0,75 (fora, 2,356). Na de 4, 6 e 8, o trilho
  de dentro fica com raio 0,125 · 0,083 · 0,0625 célula (0,25 no mundo nas três).
- Plana; a versão inclinada é a `curva-c-inclinada` (50.6). Pode subir e descer como as outras curvas.
- Paleta: grupo "CURVAS", teclas **G** (esquerda) e **H** (direita). Ícones `icone-curva-c-esquerda/direita`, de
  `gen-texturas.js` (as curvas do gerador aceitam `r`). A malha e a zebra são as de curva de sempre.
- Identidade e ids antigos não mudam: é só uma peça nova.

### 50.2 Fechar sozinho (Q)

`TrackCloser.Moves` ganhou os movimentos 9 e 10 (C à direita e à esquerda), **só para percorrer** a pista que já existe
(como o loop): a busca não coloca a C. `MovesOf` e `Mirror` (9 ↔ 10) tratam a peça. O deslocamento é exato na grade
(0 ou ±1, ou ±√2/2 na diagonal).

Teste (`script eval`): largada, reta comprida, C à direita, reta comprida, reta curta; o Q fechou com 7 peças. A C sai em
(0; −1) com rumo −180 partindo de (0; 0) rumo 0.

### 50.3 Física e IA

A física é a de qualquer curva (`kap = 1/raio` do trilho). Na pista de 2 o limite do trilho de dentro é 2,69 (o de fora
4,66), contra ~11 de final: é preciso quase parar.

A IA errava a C: entrava acima do limite (`AiBase` até 1,15, contando com a derrapagem) e o freio de verdade perde força
em baixa velocidade, menos que o `AiBrake 20` que ela supõe. Na C (fora do sorteio de erro, `m > 1,25`) ela agora entra
no limite (`m ≤ 1`) e calcula a frenagem com `AiBrakePin 10`. As outras peças não mudam.

Teste: oval largada · reta comprida · C · reta comprida · reta curta · C, 60 s de IA.

| | antes | depois |
|---|---|---|
| qualidade 100, pista de 2 | trilho de dentro: 6 saídas, sem volta limpa | 0 saídas, melhor volta 2,90 |
| qualidade 100, pista de 4 | trilho 4: 10 saídas | 0 saídas |
| qualidade 60, pista de 8 | — | 0 saídas |

Não testado em Play: a malha e o ícone vistos no jogo.

### 50.4 Tamanho da C (raio)

A C selecionada ganha no painel o segmentado **Tamanho: 1 · 2 · 3 fileiras** (`TrackBuilder.SetHairpin`, com desfazer).
Raio `n · 0,5` célula no eixo (`PieceCatalog.HairpinOf(n)`, `MaxHairpin = 3`): a saída fica `n` fileiras ao lado,
no mesmo ponto da entrada e com o rumo invertido. Com `2R` inteiro, a ponta sempre cai na grade.

- `TrackPiece.raio` (1 a 3) e `"raio"` no JSON, só na C. Sem o campo, vale 1.
- Identidade: `:r2` ou `:r3` depois de `tipo:sentido:altura`. A C de raio 1 continua com a identidade de antes.
- Q: movimentos 11 a 14 (raio 2 e 3, à direita e à esquerda), também só para percorrer. `Mirror` troca 11 ↔ 12 e 13 ↔ 14.
- IA: `AiCar` usa o comprimento da C do raio certo, e o cuidado da 50.3 (`m ≤ 1`, `AiBrakePin`) vale para todos os
  raios (`q.def.IsHairpin`; antes comparava com a peça de raio 1 e as C maiores eram tratadas como curva comum).
  Teste: o oval da 50.3 com as duas C no mesmo raio, 60 s de IA. Raio 2 e 3, pistas de 2 e 4, qualidade 100 e 60:
  0 saídas. Melhor volta na de 2 (q100): 2,73 · 2,94 · 2,80 para raio 1 · 2 · 3.

Teste (`script eval`): largada, reta comprida, C, reta comprida, reta curta. Nos 3 raios e nos 2 lados, a C saiu em
(6; ±n) com rumo 180 e o Q fechou (7, 7 e 8 peças). Ida e volta pelo JSON manteve o raio; identidades `5ce0b447`
(raio 1), `04298fe7` (2) e `03298e54` (3).


### 50.5 Aderência da C

A C aguenta **1,35× a força lateral** da curva plana (`PieceCatalog.HairpinGrip = 1.35f`, via `PieceDef.GripMultiplier`,
o mesmo caminho da curva inclinada). Vale para os 3 raios. A IA já lê a aderência do ponto (`q.grip`), então entra mais
rápido sozinha. É só física: geometria, JSON e identidade não mudam (os recordes de pistas com C ficam mais fáceis).

Limite na C de raio 1, pista de 2 (velocidade final ~11):

| | dentro (r 0,25) | fora (r 0,75) |
|---|---|---|
| antes | 2,69 | 4,66 |
| × 1,35 | 3,13 | 5,41 |

O valor começou em 1,7 e baixou para 1,35 (o texto desta seção ficou com o antigo até a 50.6).

### 50.6 Curva em C inclinada

- **A peça:** id `curva-c-inclinada` (`PieceCatalog.HairpinB`, `HairpinBOf(raio)`), a mesma geometria da C (180°,
  raio `n · 0,5`, 1 a 3 fileiras, `"raio"` no JSON) com `Banked = true`: a inclinação de 15° das curvas inclinadas, o
  material listrado e o muro do lado de fora. `PieceDef.IsHairpin` agora é `Angle ≥ 179°`, então a C inclinada usa
  tudo da C: o segmentado Tamanho, o `:r2`/`:r3` da identidade, o Q (movimentos 9 a 14, só para percorrer) e o cuidado
  da IA (`AiBrakePin`). Malha, material e transição para a vizinha (`Spill`) são os de qualquer curva inclinada.
- **Aderência:** `HairpinBankGrip = HairpinGrip × BankGrip` ≈ 2,3× a curva plana. Limite na de raio 1, pista de 2:
  dentro 4,08, fora 7,06 (a plana: 3,13 e 5,41).
- **Paleta:** grupo "CURVAS INCLINADAS", teclas **N** (esquerda) e **M** (direita), em `AllKeys`. Ícones
  `icone-curva-c-inclinada-esquerda/direita` (e `icone4/6/8-`), de `gen-texturas.js` (`r:.5, bank:true`).
- **Carreira:** abre junto com a C (`Progresso.ItemOf`: grupo `curva-c`, prova `regional-3`).
- Identidade e ids antigos não mudam: é peça nova. A C plana continua com o mesmo texto de identidade.
- **Teste** (`script eval`):
  - largada, reta comprida, C inclinada, reta comprida, reta curta: nos 3 raios e nos 2 lados, a C sai em (6; ∓n)
    com rumo 180 e o Q fecha com 7, 7 e 8 peças, sem sobreposição. JSON de ida e volta mantém id, raio e inclinação.
  - Oval largada · reta comprida · C · reta comprida · reta curta · C (as duas iguais), 60 s de IA, sem batida nem
    turbo: 0 saídas em todos os casos (raio 1 e 3, pistas de 2 e 4, qualidade 100 e 60). Melhor volta, trilho 1:

| | plana | inclinada |
|---|---|---|
| raio 1, pista de 2, q100 | 2,68 | 2,25 |
| raio 3, pista de 2, q100 | 3,15 | 2,65 |
| raio 1, pista de 4, q100 | 3,80 | 3,28 |
| raio 3, pista de 4, q100 | 4,45 | 3,52 |

  - Identidade do oval segue `a34f4cb9`. Textos traduzidos nas cinco tabelas.
  - Vista na tela: a C inclinada de 35° (raio 2), com muro do lado de fora e lateral até a mesa (50.7). O ícone no
    painel não foi visto.

### 50.7 Inclinação escolhida em cada curva inclinada

- **O que faz:** com uma curva inclinada selecionada (longa, curta ou C), o painel mostra o segmentado
  **Inclinação: 15° · 25° · 35°** (`PieceCatalog.BankAngles`, `TrackBuilder.SetBank`, com desfazer). É **só visual**:
  a aderência continua `BankGrip` (e `HairpinBankGrip` na C), então a identidade da pista e os recordes não mudam.
- **Dados:** `TrackPiece.incl` (graus; 0 = `BankAngle` 15°, o das pistas antigas), `BankDeg` e `BankTan`. No JSON,
  `"inclinacao"` (só nas inclinadas; sem o campo, 15°; lido entre 5° e 45°). A curva inclinada nova (paleta e
  fantasma) entra com **25°** (`NewBank`). As inclinadas que o Q põe seguem o ângulo que a pista mais usa
  (`TrackCloser.BankDeg`, posto pelo construtor antes da busca, para a regra da ponte valer durante ela).
- **Superfície** (`TrackLayout.SurfaceY`): a borda de fora sobe `tan(ângulo)` célula (15° 0,268 · 25° 0,466 ·
  35° 0,700). Malha, muro, travessas, folga das pontes e o deitar do carrinho (`CarBank`) saem todos da `SurfaceY`;
  nada mais lê o ângulo.
  - Vizinha plana: a transição (`Spill`) leva a tangente da vizinha (`Segment.bankTanIn/Out`, `SpillTan`) e fica
    mais longa com o ângulo: `SpillLength` (ou `OppositeSpillLength`) × tan(ângulo)/tan(15°), no mínimo × 1 e sem
    passar da peça (`SpillScale`). A descida da borda tem a mesma rampa em qualquer ângulo: 15° em 1,5 célula,
    25° em 2,6, 35° em 3,9.
  - Duas inclinadas para o mesmo lado com ângulos diferentes: na emenda as duas ficam na média e cada uma chega ao seu
    ângulo a `CrossLength` (1,5 célula) dentro dela.
- **Base maciça** (`TrackPieceView`, `solid`): na inclinada no chão e na vizinha plana que recebe a inclinação, as
  laterais e as tampas descem até a mesa, como no salto. Antes a lateral tinha só a espessura da pista e, com a borda
  de fora alta, via-se o lado de baixo da superfície por trás da peça. No alto não muda (fundo e pilares).
- **Pilar da pista de 2** (`BuildPillars`): vai até `SurfaceY` no eixo, como o da pista de 4 ou mais. Antes ia até o
  nível da peça e, na inclinada no alto, ficava metade da subida da borda abaixo da pista (0,13 célula em 15°, 0,35 em
  35°). Loop e salto continuam até a base da peça. **Não visto na tela.**
- **Ponte por cima** (`TrackLayout.BankLift`): a borda de fora mais o muro (`BankWallTop 0,15`) não podem passar da
  altura livre embaixo da ponte (`BridgeRoom 0,6` célula). O que passa sobe os pontos da inclinada na conta de
  sobreposição (em níveis), e a ponte por cima vira sobreposição: 15° e 25° deixam, 35° não. Vale no construtor e no Q.
- **Teste** (`script eval`): curva longa 15° (sem campo), longa 35°, reta curta, C 25°, reta comprida. Meio das
  peças na borda de fora: 0,2679 · 0,7002 · 0,4663 (= tan). Emendas 15|35 (0,4841 dos dois lados), 35|reta, reta|C e
  C|reta sem degrau; maior passo em 1/200 de peça 0,007. JSON de ida e volta mantém o ângulo; identidade igual com e
  sem ângulo; sem o campo vale 15°. Captura (Play): C de 35° e de 15°, raio 2, na pista de teste.
  - Reta comprida depois de curva longa inclinada: a borda de fora zera em 1,49 · 2,59 · 3,90 célula (15° · 25° ·
    35°), rampa máxima 0,268 nos três.
  - Reta no nível 1 por cima de uma C inclinada no chão (raio 3): sobreposição só em 35° (a ponte e a C).
  - Q (largada, reta comprida, C inclinada, reta comprida, reta curta) com `BankDeg` 15 e 35: fecha com 7, 7 e 8 peças
    e as inclinadas postas ficam no ângulo pedido.
  - **Não visto na tela:** a base maciça (a captura em modo de edição não enquadrou a pista).

## 51. Fogos no fim do campeonato

Quando a última bateria é salva (`Champ.CurrentHeat(C) < 0`), o `RaceController` chama `Fogos()` (`Race/RaceController.Fogos.cs`). Vale no offline (`ChampSave`), no host online (`OnlineCommit`) e no visitante (mensagem `res`).

- Um `ParticleSystem` "Fogos" (criado na primeira vez, material `sparkMaterial`) solta foguetes por `Emit`: posição sorteada dentro de `builder.Info.bounds`, velocidade para cima de 7 a 9 (× escala), cor `HSVToRGB(aleatório, 0,85, 1)`, vida 0,8 a 1,1 s, gravidade 0,25.
- Ao morrer, o foguete dispara o subemissor "Estouro" (`Death`, `InheritColor`): 150 faíscas em esfera, velocidade 2,5 a 3,2 (× escala), arrasto 1,2, gravidade 0,35, vida 1,0 a 1,6 s, apagando nos últimos 40%.
- Constantes: `FogosTempo 8` s, `FogosIntervalo 0.15` s, 2 ou 3 foguetes por vez, `FogosEstouro 150`, até 12000 partículas. Tamanhos e velocidades vezes `builder.Scale` (pista de 4, 6 e 8).

Teste (Play, `SendMessage("Fogos")` + 70 `Step`): 2 foguetes no ar e 270 faíscas (3 estouros × 90); na captura, estouros coloridos sobre a mesa.

## 51. Meia-curva que se ajusta à grade (S de meias-curvas)

**Problema.** A meia-curva (raio 2,5) anda 1,768 × 0,732 células. Para o mesmo lado as sobras se anulam; num S (direita e
depois esquerda, ou o contrário) elas somam e a ponta fica (0,23; 0,46) fora da grade, com parte do erro de lado na
diagonal, que reta nenhuma corrige. O Q não fechava.

**Correção.** `TrackMath.Fit(def, pose, dir)` (substitui `PieceDef.At` onde o `Segment` é montado): se a peça é uma
meia-curva (plana ou inclinada) que sai da diagonal e a ponta não cai na grade (`TrackMath.GridSnap`: meio da fileira e
divisa das células), ela vira `def.Fitted(raio, lead)`: uma reta de `lead` células na diagonal e depois o arco com outro
raio. As duas incógnitas saem de um sistema 2 × 2 (reta na direção de entrada + arco de raio unitário × raio), testando os
9 pontos da grade em volta; vale o de raio entre 1,5 e 3,5 (`FitRadiusMin/Max`) e lead ≥ 0 com menor
|raio − 2,5| + 0,25·lead. Na mesma direção (sem S) a ponta já está na grade e a peça não muda.

- De ré (peças atrás da largada) é a mesma conta na pose invertida (`TrackMath.FitBack`); `PieceDef.Reversed` põe a reta
  depois do arco (`LeadLast`) e o `EntryFor` usa ela.
- `CenterLength` e `LaneLength` somam o lead; na `RaceSim` a curvatura é 0 no trecho da reta (`OnArc`). A malha amostra
  `PoseAt`, que faz reta + arco.
- Fantasma do construtor usa o `Fit` também.
- **Q (`TrackCloser`):** `Apply` refaz o ajuste quando uma meia-curva sai da diagonal e o resultado exato tem parte em √2
  (fora da grade): converte a ponta ajustada (que é ponto da grade) para a forma exata. A árvore de ré da busca não
  ajusta, só descarta esse movimento, porque as peças dela são montadas para a frente depois.
- Ids, JSON e identidade não mudam. Pistas salvas com S de meias-curvas mudam de forma (o fim do S passa a cair na grade).

**Teste** (conta em Python, a mesma do `Fit`, origem (0; 0,5) rumo 0):
- S direita → esquerda: raio 2,328, lead 0,828 (2√2 − 2), ponta (4; −1,5); com 1, 2 e 3 retas curtinhas diagonais
  no meio: (5; −2,5), (6; −3,5), (7; −4,5). Esquerda → direita, simétrico.
- Mesmo lado: raio 2,5 e lead 0, como antes.
- Rascunho do usuário (8 retas compridas, 3 meias à direita, 2 retas, meia D, meia E, meia D): termina em (68; −4,5),
  rumo 180, na grade.
- Na Unity (`script eval`, `TrackLayout.Build`): S → (4; −1,5) R 2,328 L 0,828; S com curtinha → (5; −2,5); mesmo lado → (2,5; −2), R 2,5. Q em largada + reta comprida + S: fechou com 8 peças, `closed`, sem sobreposição.
- Não visto no Play: a malha do S ajustado.

## 52. Ajuste do carro com quatro peças: motor, pneu, bolha e chassi

Feedback dos testes: cada peça com um papel só dela. O **pneu** diz onde fica o limite da curva; o **chassi** diz o que acontece perto desse limite; a **bolha** é a aerodinâmica, que vale mais quanto mais rápido; o **motor** é o comportamento na reta. Cada peça tem três opções e a do meio é o **padrão**: com as quatro no padrão a física é bit a bit a de antes (todos os multiplicadores em 1, a aerodinâmica em 0).

### 52.1 As peças (`CarSetup`, em `Race/RaceSim.cs`)

| Peça | 1 | 0 (padrão) | 2 |
|---|---|---|---|
| `motor` | **curto**: aceleração +8%, final −4,5% | padrão | **longo**: aceleração −8%, final +4,5% (seção 86; antes ±2,5% e ±1,25%) |
| `pneu` | **macio**: aderência +3%, final −1,5% | médio | **duro**: aderência −3%, final +1,5% |
| `bolha` (`CarBody`) | **asa**: aerodinâmica +3,5%, final −0,8% | padrão | **lisa**: final +3%, aerodinâmica igual à do padrão (seção 82; antes: aerodinâmica −3,5%, final +0,8%) |
| `chassi` (novo) | **leve**: resposta +20% (seção 86; antes 12%), a derrapagem enche 10% mais rápido e esvazia 40% mais devagar | padrão | **pesado**: resposta −20%, a derrapagem enche 10% mais devagar e esvazia 40% mais rápido |

Constantes (estáticas, para a calibração variar): `MotorAccel 0.08`, `MotorTop 0.045` (seção 86), `TireGrip 0.03`, `TireTop 0.015`, `BodyAero 0.035`, `BodyTop 0.008`, `BodySlick 0.03` (seção 82), `ChassiResp 0.2` (seção 86), `ChassiSlip 0.1`, `ChassiDecay 0.4`. Arquivo antigo sem `chassi` abre com o chassi padrão; `Clamped` prende as quatro em 0–2.

### 52.2 Onde entra no passo

| Propriedade | Conta | Onde |
|---|---|---|
| `Top` | (1 ± `MotorTop`) × (1 ± `TireTop`) × (asa 1 − `BodyTop` · lisa 1 + `BodySlick`) | velocidade final; o turbo multiplica por cima |
| `Accel` | 1 ± `MotorAccel` | o empurrão do motor: `Accel × su.Accel × (T × top − v)` |
| `Resp` | 1 ± `ChassiResp` (leve +) | o freio: `−(Brake × v + Brake0 × S) × Resp` |
| `Ramp` | `Accel × Resp` | o acelerador chega a 100% em `ramp / Ramp` segundos |
| `Grip` | 1 ± `TireGrip` | aderência em qualquer velocidade |
| `Aero` | ± `BodyAero` | aderência × (1 + `Aero` × (v / (vmax × S))²) |
| `Slip` | 1 ± `ChassiSlip` (leve +) | quanto a derrapagem enche: `(ratio − 1) × SlipGain × Slip × dt` |
| `Decay` | 1 ∓ `ChassiDecay` (o leve esvazia devagar) | `SlipDecay × Decay × dt` |

`ratio = v² × k / (grip × S × Grip × q.grip × (1 + Aero × vr²))`, com `vr = v / (vmax × S)`. A velocidade-limite de uma curva sai de `CarSetup.CurveV(G, k, Aero, V) = √(G / (k − G × Aero / V²))` (sem aerodinâmica, √(G / k), como antes). A IA usa a mesma conta para saber quanto frear, e o cartão "Carro" também.

### 52.3 Calibração

`script eval --timeout 590 'return Autorama.SetupCalib.Run(0, 5);'`: as **81** combinações (cerca de 15 s). O "8 com ponte" da biblioteca sai como ABERTA (ver 52.8), então ficam cinco pistas. `Sens(0, 5)` liga um número de cada vez (9 números agora). O piloto de teste é o da 47.3: ele aproveita a folga da derrapagem ao máximo, então o chassi vale mais para ele do que para gente.

Resultado com os valores da 52.1 (média das 27 combinações com a opção contra a média geral, em %; negativo = mais rápido):

| Pista | Padrão (s) | Motor curto / longo | Bolha asa / lisa | Pneu macio / duro | Chassi leve / pesado | Melhor · pior |
|---|---|---|---|---|---|---|
| Oval | 22,067 | −0,07 / +0,03 | −1,11 / +1,20 | −1,44 / +1,13 | +3,18 / −2,54 | −6,19 · +5,44 |
| Retas longas | 23,033 | +0,35 / −0,36 | +0,46 / −0,47 | +0,82 / −0,79 | −1,45 / +1,58 | −2,82 · +3,18 |
| Retas longas inclinada | 20,483 | −0,47 / +0,38 | −2,51 / +2,57 | −2,46 / +2,61 | +1,44 / −1,89 | −7,81 · +8,06 |
| Quadrado | 14,350 | −0,17 / +0,07 | −1,44 / +1,31 | −1,64 / +1,60 | +2,56 / −1,21 | −4,76 · +8,71 |
| Oval curto | 12,517 | −0,17 / +0,13 | −0,06 / +0,02 | 0,00 / +0,10 | −2,05 / +2,42 | −2,40 · +3,86 |

- Toda opção ganha em pelo menos uma pista: longo, lisa, duro e leve nas Retas longas; curto, asa, macio e pesado nas pistas de curva; o leve também no Oval curto.
- O caminho: o primeiro chute (motor 12%, resposta 25%, derrapagem 60%, aerodinâmica 4%) deixava o curto e o pesado ganhando em todas as pistas. O `Sens` mostrou que a resposta do chassi vale de 1 a 1,7% de volta a cada 10%, e a derrapagem de 2 a 3% a cada 10% nas pistas de curva; o pesado só deixou de dominar com a derrapagem em 10%.
- A diferença entre a melhor e a pior combinação (até ±8%) é maior que a da primeira versão (±2%), porque são quatro peças somando.

### 52.4 O carro padrão não mudou

Robôs de qualidade 100, 5 voltas, colisão e turbo ligados, `Random.InitState(7)`, passo de 1/60 s, todos no padrão: Oval 23,7331429 · 23,2164841 s; 8 com ponte 32,3163452 · 32,33301 s. Os mesmos números, em todas as casas, com o código de antes desta seção (o `RaceSim` e o `SetupCalib` antigos de volta por `git stash`, recompilados). Por construção: com tudo no padrão, cada termo novo multiplica por exatamente 1 ou soma 0.

### 52.5 Robôs

`AiCar`: pista com **≥ 45%** do comprimento em curva → curto · asa · macio · **pesado**; menos → longo · lisa · duro · **pesado**. Chassi pesado sempre: a IA freia pelo limite da curva e não usa a folga da derrapagem, então o leve só tiraria a margem. Teste (robô 100, 5 voltas, sem colisão nem turbo; trilho 1 com o padrão, trilho 2 com o ajuste da IA): Oval 23,733 → 23,033 s, Quadrado 15,050 → 14,550 s, Retas longas 23,316 → 22,500 s, nenhuma saída.

### 52.6 Interface, carrinho e rede

- **Cartão "Carro":** quatro linhas (Motor, Bolha, Pneu, Chassi) e seis barras: Final (meia barra = 4%), Aceleração (5%), Aderência (`Grip`, 6%), Aerodinâmica (`1 + Aero`, 5%; até a seção 82 eram Curva lenta e Curva rápida, `Grip × (1 + Aero)`), Agilidade (`Resp`, 15%) e Estabilidade (`1 / Slip`, 15%). Com chassi leve ou pesado aparece uma frase embaixo ("responde rápido, mas escapa fácil no limite da curva" · "mais lento no gatilho, perdoa o exagero na curva"). A linha da curva plana usa `CurveV`. As barras se chamavam Resposta e Tolerância; o nome mudou porque "tolerância" era difícil de explicar aos jogadores.
- **Carrinho** (`CarView.SetChassi`): o leve tem uma placa prata embaixo (0,5 × 0,2); o pesado, uma placa escura mais grossa com o ímã vermelho (0,12 × 0,12); o padrão não tem placa. Trocar a bolha ou o chassi remonta o carrinho (`Rebuild`).
- **Rede:** protocolo **4** (`OnlineClient.Protocol` e `PROTOCOL` do servidor): o código do ajuste vai até 162 (48.3) e o servidor prende `car` em 0–162. Cliente de protocolo 3 é recusado.

### 52.7 Testes

- `CarCode`/`CarOf`: as 81 combinações × pronto/não vão e voltam, máximo 162.
- `CurveV` com asa + macio, r = 2,25, grip 30, vmax 14: v = 8,390 (sem aerodinâmica, 8,338), e a razão do passo nessa velocidade dá 1,0000.
- `npm test` (com "a escolha do carro (car, cs) chega ao host, presa nos limites": 999 → 162) e `OnlineSmokeTest`: tudo ok.
- Play (corrida de robôs, macio · pesado contra asa · duro · leve): faixa vermelha e branca nas rodas. A placa do chassi quase não aparece na câmera de perseguição.

### 52.8 O que ficou de fora

- O `TrackSave.Eight()` (o "8 com ponte" de exemplo) sai como pista **aberta**: `closed` e `closedXY` falsos, ponta a 4 células da largada. Não vem desta seção (a geometria não mudou aqui); por isso a calibração não mede o 8.

## 53. Pausa no P

`Race/RaceController.Pause.cs`. **P** pausa e continua na corrida livre, no campeonato e no online (P virou tecla reservada em `Controles.Reservada`). Vale com a prova andando (`Countdown`, `Running` ou `Switch`).

- **Parado:** `PauseTick` devolve verdadeiro e o `sim.Step` não roda. O relógio da prova não anda (a volta não conta o tempo parado) e os motores ficam mudos (`AudioTick` com `!Paused`). O banner do meio mostra "Pausado"; offline, com **Continuar (P)** e **Voltar ao grid**.
- **Continuar:** **3 s** de contagem ("Volta em 3") antes de andar de novo (`PauseResume`).
- **Online:** o visitante manda o P no `in` como um contador (`pz`, igual ao de recolocar; o primeiro `in` de cada um só guarda o número). Quem decide é o host:
  - pausa quem está na bateria (e o host), até **`PauseMax` = 3** vezes por piloto por bateria (zera em `OnlineHeatLoaded`);
  - continua quem pausou ou o host; depois de **`PauseLong` = 60 s** a corrida volta sozinha;
  - avisa todos num `ev` `pause` (`pz` 1 pausado, 0 voltando; `by` = quem pausou), repetido a cada 1 s enquanto pausado, para quem entrar no meio;
  - o visitante também não simula enquanto pausado e conta os 3 s quando chega o `pz = 0`; o snapshot corrige a diferença.
- Servidor: repassa `pz` (0 a 1.000.000). Teste novo: "o contador da pausa (pz) chega ao host".
- Não testado em Play: a pausa offline e online.

## 54. Posição em cima dos carros (F1) e número no minimapa

- **Etiquetas** (`Race/RaceController.Tags.cs`): "1º", "2º"… na cor do painel de cada carro, acima dele (`TagUp` = 0,25 célula × `Scale`); o líder maior e com a setinha ▼. Mesma ordem do HUD (`Order()`). Uma etiqueta por carro em cada quadro da tela dividida; some fora do quadro, atrás da câmera, com o carro fora da pista e no carro da câmera em primeira pessoa. São posicionadas no evento `TopDownCamera.Moved` (depois de cada câmera se mover no `LateUpdate`), para não ficarem um quadro atrás.
- **F1** liga e desliga, com aviso: **ligada** (o padrão) mostra a posição, o nome curto do HUD (a 75%) e, só no carro do jogador (humano na corrida livre e no campeonato, trilho local no online: `TagMine`), embaixo, "+0,8 s" até o carro da frente (a 70%); **desligada** não mostra nada. Fica em `RaceSettings.carTagMode` (0 desligada, 1 ligada; os antigos 2 e 3 contam como ligada), mas **o jogo sempre abre com ela ligada** (`RaceController.Start` põe 1 depois do `Load`). F1 é tecla reservada.
- **Líder:** no carro do jogador que está em 1º aparece, em verde, "−0,8 s": quanto o 2º está atrás (`TagGap(líder, 2º)`, o tempo desde que o líder passou por onde o 2º está agora). Recompilado; não visto no Play.
- **Tempo até o da frente** (`TagRecord`, `TagGap`): sempre (ligada ou não, para o tempo já aparecer quando liga no meio da prova), a cada `TagSample` = 0,05 s de prova guarda o `Dist` de cada carro (bandeiradas + fração da volta, o mesmo da ordem). O tempo de um carro é quanto faz que o da frente passou pelo `Dist` dele agora (busca binária e interpolação no histórico do da frente); vale também com volta de diferença. Só com a prova andando; não aparece no líder, em quem já chegou nem antes de o da frente ter histórico. O histórico zera quando o relógio da prova volta (nova largada). O `Dist` guardado nunca desce (quem sai da pista volta antes da peça): a busca binária precisa dele crescendo. Bugs de o tempo sumir: antes o histórico só gravava no modo 3, então ao ligar no meio da prova o da frente não tinha passado pelo ponto ainda no histórico (−1, sem tempo) até alcançar; e uma saída de pista do da frente deixava o histórico com a distância voltando, e a busca errava. Teste (Oval, robôs 100 e 55, 5 voltas, sem colisão nem turbo): o tempo calculado na linha de chegada contra a diferença real de passagem, volta a volta, 0,061/0,050 · 0,327/0,333 · 0,621/0,617 · 0,945/0,950 · 1,180/1,183 s (diferença de até 0,011 s; a passagem real é medida no quadro de 1/60 s). Não visto no Play.
- **Placar do topo** (`UpdateRaceClock`, `.race-clock`): em cima das fichas, grande, para não precisar abrir o painel (Tab). Por voltas: "VOLTA 3/5" (a do jogador, se só um carro é deste computador, `TagMine`; senão a do líder, com "· líder") e embaixo o tempo de prova; na última volta, "ÚLTIMA VOLTA" na cor de alerta. Por tempo: quanto falta (`Clock`: m:ss, arredondado para cima) e embaixo "faltam · manche 1 de 2"; vermelho nos últimos 10 s. Aparece na contagem, na prova e na troca de trilho; some no grid e no resultado. Vale na corrida livre, no campeonato, na carreira e no online. Recompilado; não visto no Play.
- **Minimapa:** o ponto de cada carro passou de raio 4,5 para **8** (`DotR`), com o número da posição no meio: um `Label` por carro (`minimap-num`) posto em cima do ponto (`ToMap`), com letra escura nas cores claras e clara nas escuras.
- Estilos: `car-tags`, `car-tag`, `car-tag--lider`, `minimap-num`.
- Play (Oval, 2 robôs, câmera de perseguição): as duas etiquetas e os números 1 e 2 no minimapa aparecem. A primeira altura (0,42) deixava a etiqueta longe do carro e foi baixada para 0,25; essa altura nova não foi vista no Play.

## 55. Fantasma na corrida livre e gravação da corrida

**Gravação** (`Replay/CarTape.cs`), separada do fantasma para servir a outras repetições (melhores momentos etc.):
- `CarFrame`: `t` (relógio da prova), `x`, `z`, `y`, `heading`, `pitch`, `bank`, `v`, `off`. É a pose que o `PlaceCars` usa (`CarPose`, `CarBank`).
- `CarTape`: lista de amostras; `At(t)` interpola (rumo e inclinação por `LerpAngle`, `off` da amostra de antes); `Slice(t0, t1)` recorta com uma amostra antes e uma depois e conta o tempo a partir de `t0`; `ToBase64`/`FromBase64` em binário (33 bytes por amostra).
- `RaceRecorder`: grava todos os carros presentes a `Rate` = 30 amostras por segundo de prova (folga de 1e-4 s, senão a 60 Hz pegava uma a cada três passos), só com a prova correndo; `force` grava fora do ritmo (e com a prova já acabada), para ter a amostra do instante em que a volta fecha. O relógio voltou: zera.

**Fantasma** (`Race/RaceController.Ghost.cs`, `Replay/GhostStore.cs`):
- Só na corrida livre (`GhostFree`: aba Corrida, fora do campeonato e do online). Um fantasma por pista: a melhor volta limpa de um piloto de gente, qualquer trilho, qualquer carro. Fica em `autorama/fantasmas/<identidade>.json` (`GhostFile`: `lap`, `date`, `lane`, `carro`, `vmax`, `grip`, `ramp` da hora e `tape`). A identidade é a dos recordes (`FreeTrackHash`, tirado do cartão de recordes).
- Grava: `LapDone` (o `RaceSim` só chama para volta sem turbo e sem troca de trilho) de carro de gente guarda `(k, t − volta, t)`; no fim do `PlaceCars` (`GhostTick`), depois da amostra forçada, se a volta for melhor que a salva, recorta, salva e mostra "Novo fantasma!" no painel do piloto (só com o fantasma ligado). Grava sempre, ligado ou não.
- Repete: com `RaceSettings.ghost`, um fantasma para cada piloto de gente presente, no tempo `sim.t − lapStart` dele; larga junto a cada volta (a 1ª, do grid) e some quando a gravação acaba, quando o piloto chega ou fora da prova. A pose é a do trilho onde foi gravado. A física não sabe dele: não bate, não tem som nem faísca.
- Visual: `CarView` com `MakeGhost`: um material URP/Lit transparente (azul-claro, alfa 0,35, sem ZWrite, sem sombra) em todas as peças, também depois de trocar bolha e chassi. A bolha e o chassi são os do carro gravado. Atenção: no build, o shader precisa da variante `_SURFACE_TYPE_TRANSPARENT` (não conferido).
- Interface: seção **FANTASMA** na aba Corrida, depois de PILOTOS: o toggle "Correr contra o fantasma" e, ligado, a volta, o trilho, a data, um aviso se a velocidade máx., a aderência ou o tempo até 100% eram outros, e o cartão do carro do fantasma (`DrawCarCard`, só para ver).
- Testes (`script eval`, sem cena, Oval, robô 80 no trilho 1, 3 voltas): voltas 5,150 · 4,850 · 4,900 s com 156 · 147 · 148 amostras (~6,8 mil caracteres em Base64), a pose do fim do recorte igual à do carro na linha (erro 0), ida e volta pelo Base64 igual; `Slice`/`At` conferidos numa trilha sintética. **Não visto no Play.**

## 56. Efeitos: rastro do turbo, fumaça e marca de pneu

`Race/RaceController.Vfx.cs` (partial). Só lê o `CarState` (`boost`, `turbo`, `slip`, `v`, `air`, `mode`), que o online já manda no snapshot. Por isso funciona igual offline e online, e a física não muda. `CreateVfx()` roda no `Start` depois do `CreateSparks`; `UpdateVfx(k, st)` roda no `PlaceCars` depois de posicionar cada carrinho; `FlushVfx()` envia a malha das marcas uma vez por quadro. Em pausa (`Paused`) nada sai. Todos usam um material `Sprites/Default` criado em tempo de execução (cor por vértice, alfa), sem asset novo.

- **Rastro do turbo:** um `TrailRenderer` por carro, filho do carrinho, em (−0,27; 0,07; 0) local. Liga com `boost && turbo > 0`, no trilho e fora do ar. `TrailTime 0.35` s, largura 0,18 → 0, de branco a laranja a vermelho, alfa 0,9 → 0.
- **Fumaça:** um `ParticleSystem` só, em espaço do mundo, com `Emit` alternando os dois pneus traseiros (−0,185; ±0,145 local). Taxa `SmokeRate 140`/s × `(slip − SmokeSlip)/(1 − SmokeSlip)`, com `SmokeSlip 0.25` e `v > SmokeMinV 0.3`. Vida de 0,8 a 1,2 s, tamanho de 0,25 a 0,4 que cresce de 0,6× a 3×, alfa de 0,75 a 0, 0,06 acima dos pneus, textura radial gerada (`SmokeTexture`, 32×32), `maxParticles 1500`.
- **Marca de pneu:** uma `Mesh` dinâmica com `SkidMax 3000` faixas num buffer circular (as mais velhas são substituídas). Com `slip > SkidSlip 0.5`, cada pneu traseiro grava um quad do ponto anterior ao atual a cada `SkidStep 0.02`, com meia-largura `SkidW 0.035` e `SkidLift 0.003` acima do chão (segue a rampa e o banking pela pose do carro). Cor (20, 20, 20), alfa até 200 conforme o `slip`.
- **Limpeza:** `RaceSim.Resets` (evento novo no fim do `Reset`) chama `ClearVfx`: apaga os rastros, a fumaça e as marcas. Um salto de mais de `VfxJump 1` entre quadros (volta ao trilho, grid) limpa o rastro e corta a marca, para não riscar a mesa.
- **Teste** (Play, `script eval`, carro 0 forçado com slip 0,8, v 2 e turbo por 30 passos): `Sprites/Default` encontrado, 29 partículas de fumaça, rastro ligado com 19 pontos, 58 faixas de marca; depois do `Reset`, 0 faixas. **Não visto na tela.** No build, `Sprites/Default` precisa estar nos shaders sempre incluídos (é o padrão do projeto Unity; não conferido).
- **Batida e saída de pista** (no mesmo `UpdateVfx`, pelo estado e não pelo evento `Spark`, para aparecer também no cliente online): quando `hitFx` sobe, saem `HitSparks 10` faíscas em cada carro (20 por batida); quando `mode` vira `Off`, saem `OffSparks 12` faíscas e `OffDust 30` puffs de poeira (o sistema da fumaça, a 0,8 de velocidade para os lados e para cima). O `sim.Spark` agora só toca o som. As faíscas ficaram maiores: vida de 0,35 a 0,6 s, velocidade de 2 a 4, tamanho de 0,08 a 0,15 (eram 0,3 s, 2,2 e 0,07), `maxParticles 1500`. Teste no Play: batida 10 faíscas por carro (eram 40, exagerado); saída 12 faíscas e 30 puffs (eram 50, exagerado).
- **Poeira fora da pista:** os puffs da saída duram de `DustLifeMin 2` a `DustLifeMax 2.8` s (a fumaça do drift continua com 0,8 a 1,2). Enquanto o carro roda fora da pista (`mode Off`, `flyVel` acima de 0,3), sai poeira contínua, `DustRate 30`/s, com a mesma vida. Teste no Play (20 passos fora da pista): 41 puffs, vida máxima 2,77 s.

## 57. Perseguição: zoom maior e câmera de lado no loop

- **Zoom:** o slider **Distância** vai de `40%` a `160%` (era 70%). O limite está no `SliderInt`, no `Mathf.Clamp` de `set.cameraDistance` e em `TopDownCamera.SetDistanceScale` (0,4 a 1,6). Em 40%, a Perseguição fica a 1,36 atrás e 0,48 acima (no mundo; seção 15 para a distância atual, sem a escala da pista).
- **Loop à frente:** a cada quadro, `RaceController` pergunta `LanePath.LoopNear(s, back, ahead, out centro, out rumo)` para cada carrinho no trilho: há um ponto de loop (`kinds == 1`) entre `s − LoopCamAfter 0.5` e `s + max(LoopCamMin 1.5, v · LoopCamLead 0.6 s)`? Medidas em células × `sim.Scale`. O centro do anel é a média dos pontos do loop daquela peça, guardado em `loopCenters`. O resultado chega à câmera em `TopDownCamera.SetCarLoop(k, on, centro, rumo)`.
- **Câmera de lado** (`ApplyThirdPerson`): com o loop ligado e o carrinho sem rodar, ela escolhe o lado do anel mais perto de onde está (o sinal fica fixo até sair) e vai para `centro + normal · LoopSide 6 + cima · LoopUp 0.4` (× `trackScale`, sem a Distância, para o anel caber inteiro com 55° de campo), olhando entre o centro e o carrinho (`LoopLookCar 0.5`). A mistura com a posição de trás é exponencial (`LoopBlendRate 4`/s) nos dois sentidos, e a suavização normal da posição (`ChasePosRate`) continua por cima. Se o carrinho cai do loop (`spun`), ela volta para trás dele.
- Vale para a Perseguição, a Primeira pessoa quando ela vira Perseguição (carrinho rodando) e cada vista da tela dividida.
- **Teste** (`script eval`, pista `lavarapidohotwheels`, 8 carros, escala 4): `LoopNear` liga em s = 254,2, o loop começa em 258,3 e termina em 283,5, e ela desliga em 285,4. Centro (29,97; 11,28; 61,76), rumo 180°. Compila sem erro. **O movimento da câmera não foi visto na tela.**

## 58. Pórtico onde uma pista passa sobre a outra

Antes, cada pilar descia até a mesa sem ver o que tinha embaixo e atravessava a pista de baixo. Agora, se algum pilar de uma fileira cairia sobre uma peça mais baixa, a fileira inteira vira um **pórtico**: dois postes do lado de fora da pista de baixo e uma viga atravessando por cima dela, logo abaixo da pista de cima.

- **Onde:** `TrackPieceView.Portal`, chamado por `BuildPillars` (pista de 2) e `BuildPillars4` (pista de 4 ou mais; loop e salto ficam como estavam). `Build` recebe a pista inteira (`all`; o `TrackBuilder` passa `Segments`). A peça fantasma não tem pilar, então não muda.
- **Quem está embaixo:** `Under(l, p, reach, maxY)` amostra a peça `l` a cada 0,1 célula e aceita os pontos com `|along| ≤ 0,08`, `|lateral| ≤ reach` e superfície abaixo de `maxY = topo da viga − 0,02`. Entre esses, fica o mais perto de `p`. Não basta pegar o ponto mais perto da peça: numa hélice (curva em C subindo sobre curva em C), o mais perto é a emenda, no alto, enquanto a volta de baixo passa a 0,47 célula do pilar. Loops não contam como pista de baixo. `reach = 0,5 + 0,05/k + meia espessura do poste`.
- **Pórtico:** feito no ponto da pista de baixo embaixo do meio da fileira (ou, se o meio não estiver sobre ela, embaixo do pilar que bateu) e virado para o rumo dela. Postes em `±reach`, da mesa (`−Thickness/k`) até o topo da viga: cilindro de 0,1 na pista de 2, caixa `thin` de aço na de 4 ou mais. A viga tem `0,06/k` de altura, com o topo em `h − Thickness` (pista de 2) ou `SurfaceY − 0,06` (pista larga), e vai de poste a poste.
- **Viga sob rampa:** a viga é reta, mas a pista de cima pode descer ou inclinar ao longo dela. O topo é testado em 9 pontos do comprimento (`Closest` em cada peça, `|lateral| ≤ 0,5`). Em cada ponto que cai numa peça com superfície acima do muro da pista de baixo, o topo baixa até ficar com a mesma folga do meio da fileira. `Closest` aceita qualquer ponto do meio da peça e só nas pontas exige `|along| < 0,06`, porque numa curva a projeção estica com (R + lateral)/R.
- **Um por cruzamento:** quando dois pórticos da mesma peça ficam a menos de 0,9 célula um do outro, fica só um, e a outra fileira fica sem pilar. Se não cabe a viga acima do muro da pista de baixo (`+0,14/k`, com folga de `0,02/k`), a fileira fica sem pilar.
- **Teste** (`script eval`, pilar "sobre pista" = a menos de 0,5 célula do meio de outra peça cuja superfície fica 0,1 abaixo do topo dele): numa pista de 4 com hélice de duas curvas em C (z 0→1→2), passou de 2 pilares sobre pista para 0, com 114 pilares e 3 pórticos. No "8 com ponte", 0 sobre pista e 1 pórtico, nas pistas de 2 e de 4. A viga do 8 baixou de 0,55 para 0,495 (pista de 2) e de 0,62 para 0,551 (pista de 4). Compila sem erro. **O resultado não foi visto na tela.**

## 59. Destaque da melhor volta e do recorde (só Unity)

Vale para a corrida livre, o campeonato offline e o online (o mesmo `RaceController`).

- **Durante a corrida:** no placar sobre a mesa, o carro com a melhor volta da prova (gente ou IA; `FastestCar()`, menor `best` entre os presentes) mostra `★ 1:02.345` em roxo (`.hud-best--top`, rgb 196·120·255). O aviso no controle ficou maior: "Recorde da pista!" em selo dourado (`.pad-state--rec`, 15 px) e "Melhor volta pessoal!" / "Novo fantasma!" em selo verde (`.pad-state--pb`, 14 px).
- **Depois da corrida:** na tabela do resultado, a célula do mais rápido vira `★ melhor volta …` em roxo (`.res-cell--fast`). No campeonato, quem bateu o recorde de volta da pista na bateria (`RecordCar()`: só gente, `HumanBest` abaixo do recorde salvo) ganha o selo `RECORDE` na linha (`.res-badge`) e o aviso mostra embaixo do subtítulo o selo `★ RECORDE DA PISTA · nome tempo` (`bannerRec`, `.banner-rec`, 16 px). Antes, isso era só um " · RECORDE tag tempo" no fim do subtítulo.
- **Antes da corrida:** o cartão de recordes (seção 39) não mudou.
- **Teste:** recompilado sem erros; não houve captura de tela.

## 60. Narração da corrida (F2)

Uma faixa no topo da mesa, embaixo das fichas dos pilotos, narra a prova em tom de TV com bom humor. **F2** liga e desliga (`RaceSettings.narra`; o jogo sempre abre com ela ligada, como o F1); F2 virou tecla reservada (`Controles.Reservada`). Vale na corrida livre, no campeonato e no online (cada computador narra o que vê no próprio `RaceSim`, inclusive o espelho do snapshot; o protocolo não mudou).

- **`Race/Narrador.cs`** (puro, sem cena): recebe um `NarraQuadro` por quadro (fase, cada carro em `NarraCarro`: posição, voltas, fora, turbo, chegou, saídas, onde saiu, distância, melhor volta, aviso da ficha, nome) e compara com o anterior. As falas vão para uma fila com prioridade (1 a 3) e aparecem uma por vez em `Atual`; a prioridade 3 usa `.narra--forte` (maior, na cor de destaque).
- **`Race/RaceController.Narra.cs`**: monta o quadro (`NarraTick`, chamado no `Update` antes do online), a tecla (`NarraKeys`) e o rótulo `.narra` (logo depois de `.hud` dentro de `.race-top`).
- **Eventos:** largada; ultrapassagem e líder novo (a posição nova tem de durar `Firme 1` s; nada nos primeiros `Largada 2,5` s; o passado é quem estava firme na frente e ficou atrás, e se algum deles está fora da pista não conta, porque a posição veio da saída dele); saída de pista com contexto (veja abaixo); turbo (no máximo a cada `TurboIntervalo 15` s por carro); recorde da pista e melhor pessoal (do aviso da ficha); volta mais rápida da prova; marcos de volta; disputa (dois seguidos a menos de `DisputaGap 0,06` volta por `DisputaTempo 15` s; o mesmo par só depois de 40 s); última volta; contagem final na corrida por tempo (`Narrador.Contagem`: 15, 10, 5, 3, 2, 1; entra na hora por cima da fala da tela, sem passar pela fila: 2,5 s para 15, 10 e 5, 0,9 s para 3, 2 e 1; se o narrador pegar a contagem atrasado, só fala o número da vez); vitória; último que chega (com 3 carros ou mais).
- **Saída de pista com contexto** (`Narrador.Saida`, da mais especial para a comum): no loop; no vão do salto; batida (`batida`: o carro tocou outro, `NarraCarro.batidas` = `CarState.hits`, até `BatidaJanela 1,5` s antes); o líder (`saidalider`, prioridade 3); na reta final (`saidafinal`: depois do "Última volta!" ou nos 15 s finais da corrida por tempo); com turbo ligado (`saidaturbo`); de novo antes de `RepeteJanela 12` s (`saidarepete`); a 3ª e a 5ª (`saida3`, `saida5`); da 7ª em diante, de 3 em 3 (7ª, 10ª, 13ª…) com o número (`saidamuitas`); senão a comum (`saida`, 15 frases). Dois carros que saem no mesmo quadro viram uma fala só (`saidadupla`): a saída fica pendente até o fim do quadro.
- **Volta à pista** (`Narrador.Voltou`): o líder que sai e volta atrás narra quem herdou a ponta (`perdeulider`, prioridade 3, `{B}` é o novo líder; a posição do herdeiro fica firme para não sair também "líder novo"); quem perdeu `PerdeuMin 2` posições ou mais ouve `perdeu` (`{B}` a posição, `{T}` quantas perdeu).
- **Marcos de volta** (`Narrador.Marco`: a cada `max(2, voltas / 3)` voltas; 3 na corrida por tempo): o líder que completa o marco é exaltado ("Ana completa 3 voltas na frente de todo mundo!") e o último a completá-lo é zoado ("Caio completa 3 voltas por último. Sem pressa, a mesa não vai fugir."), este só com 3 carros ou mais. Param antes da volta que começa a última (ela e a chegada têm fala própria). Prioridade 2.
- **Volta mais rápida e recorde, com o tempo (`{T}`):** a primeira volta rápida da prova só marca o tempo; depois, quem baixa o tempo mais rápido da prova é narrado ("Melhor volta da corrida para Ana: 9,10 s!", prioridade 2). Recorde da pista (prioridade 3) vence a melhor volta, que vence o melhor pessoal (prioridade 1), no mesmo quadro.
- Teste (3 carros, 10 voltas): "Melhor volta da corrida para Ana: 9,10 s!", "Ana completa 3 voltas na frente de todo mundo!", "Caio completa 3 voltas por último. …", "RECORDE DA PISTA! Caio escreve o nome na história... desta mesa. 8,70 s!".
- **Campeonato:** a tabela projetada é a de `Champ.Standings` com a bateria atual preenchida por `SimResults` (o mesmo truque de `DrawChampStandings`), refeita a cada 0,5 s, e **só quando esta bateria fecha a etapa** (antes disso os pontos da etapa não entram). Empate em pontos: sem líder projetado. Falas: "Se terminar assim, X assume a liderança do campeonato" / "X recupera" (a troca tem de durar `CampFirme 3` s; no mínimo `CampIntervalo 25` s entre elas); na última volta da última etapa, "O título é de X se terminar assim!"; e, em qualquer bateria com 4 carros ou mais, o líder do campeonato (líder isolado, com pontos) fora do pódio por 5 s depois de 20 s de prova, uma vez por bateria. No campeonato o nome narrado é o do piloto.
- **Nome na cor do carro:** cada `NarraCarro.cor` ("#RRGGBB") vem da cor da ficha do carro (`pads[k]`, borda), e o `Narrador` pinta o nome pelo carro (`Nm`), não pelo nome: na corrida livre os robôs têm o mesmo nome e antes todos saíam na cor de um só. Nomes que não são de um carro (líder projetado do campeonato) usam `NarraQuadro.cores`, com o `Pilot.color` de cada piloto. Teste: dois robôs "IA" deram "<color=#2563EB>IA</color> assume a liderança! <color=#E0362C>IA</color> fica olhando a traseira."
- Teste da contagem (corrida por tempo, quadros de 0,05 s): "15: Quinze segundos! …", "10: Dez segundinhos e acabou!", "5: Cinco segundos e é bandeira!", "3: 3!", "2: 2!", "1: 1!", "0: Ana cruza na frente! …".
- **Fila:** `Duracao 3,6` s por fala, `Intervalo 0,6` s entre elas, no máximo `FilaMax 3` (sai a de menor prioridade), descarta a que esperou mais de `Velho 4` s (8 s na prioridade 3). Na pausa o relógio do narrador para. Os eventos têm de 3 a 15 frases em `Narrador.Frases` (a contagem final à parte), e uma frase só volta depois de sair mais da metade da lista da sua chave (`Sorteia`). `{A}` é o piloto do evento e `{B}` o outro (quem foi passado, o líder anterior, a posição).
- **Teste** (`script eval`, quadros falsos de 0,05 s): 3 carros, troca de líder, saída, turbo, última volta e chegada deram "Largada! …", "Bia assume a liderança! …", "Caio voou! …", "Lá vai Bia de turbo. …", "Sino tocando: última volta!", "Bia cruza na frente! …", "Caio chegou! …". Com campeonato (4 carros, última etapa, projeção trocando de Ana para Bia): "Se terminar assim, Bia assume a liderança do campeonato!", "Ana, líder do campeonato, está em 4º. …", "Última volta!", "Uma volta separa Bia da taça!". Recompilado sem erros; não houve teste no modo Play.
- **Teste das saídas** (`script eval`, quadros de 0,05 s, 4 carros): "Lá se foi Caio! …", "Caio gostou tanto do carpete que voltou lá." (saiu de novo 2 s depois), "O líder rodou! Ana sai da pista!", "Bia herda a liderança da saída de Ana!" (antes saía "Bia passa Davi e pula para a ponta!"), "Toque, rodada, carpete! Davi fora!", "Strike! Bia e Caio fora da pista!", "Ana foi de turbo direto para o carpete!". Com 12 saídas do mesmo carro, uma a cada 15 s, as 12 falas foram diferentes, entre elas "Três saídas…", "…Cinco vezes!…", "7 saídas para Caio…" e "Caio sai pela 10ª vez!…". Não houve teste no modo Play.

## 61. Testar a pista no construtor (▶)

- **O que faz:** o botão ▶ na barra de ações do construtor (o primeiro, antes do ↶) põe um carro IA no 1º trilho, que anda pela pista enquanto ela é montada. Clicar de novo (■) para o teste. Não tem largada, voltas, placar, recorde nem fantasma. Ele funciona **com a pista aberta**: quando chega a `TestEnd 0,3` célula (× escala) da ponta, o carro volta ao grid. Na pista fechada ele roda sem parar. Qualquer mudança na pista (`builder.Changed`) recomeça o carro do grid. Trocar de aba desliga o teste.
- **Caminho aberto:** `LanePath(segs, offset, scale, open)` com `open = !closed`. Assim o caminho tem uma passada só (sem a volta dupla do cruzamento ímpar), e `At` e `IndexAt` usam `Clamp(d, 0, Total)` em vez de `Repeat`. A IA que olha além da ponta vê o último ponto. O `open` só existe na pista aberta, que antes não corria: a corrida e os recordes não mudam.
- **`RaceSim`:** `test` (a pista pode estar aberta; o `CountLap` sai logo e não conta volta) e `StartTest()` (`Reset` e depois `Phase.Running`, sem a contagem). No fim do `Step`, com `test && !closed`, o carro `OnSlot` que passa de `Total − TestEnd × Scale` vira um `CarState` novo no grid.
- **`RaceController.Test.cs`:** `SetTest(on)` deixa só o carro 0 em `present`, com `aiSkill = TestSkill 80` e `setup` padrão. No construtor, o `Update` chama `sim.Step` só quando `testing` está ligado. `BuilderPanel.TestRequested` e `SetTestOn` cuidam do botão.
- **Teste** (`script eval`): oval sem as 3 últimas peças (aberta, `Total` 27,88). Foram 6000 passos de 0,01 s, com IA 80. O carro chegou a 27,58 e voltou ao grid 16 vezes, sem sair da pista. `laps` ficou em 0 e a fase em `Running`. Recompilado sem erros; não houve teste no modo Play.

## 62. Partida rápida (fila e sorteio da pista; protocolo 5)

- **O que faz:** na aba Online, o cartão **Partida rápida** fica acima de Criar sala. O jogador escolhe o tamanho (2, 4, 6 ou 8 carros) e uma pista fechada dele, que entra adaptada a esse tamanho (seção 32). Depois toca em **Procurar partida**. Na fila, a tela mostra "3 de 4", o tempo de espera, as pistas na disputa (repetidas aparecem com ×2) e o botão **Sair da fila**. As outras seções da entrada somem enquanto o jogador está na fila. Só larga com a fila cheia. Quando ela enche, o servidor cria uma sala privada (`room.mm`) e sorteia uma das pistas. Uma pista repetida conta uma vez por jogador que a escolheu. Em seguida o servidor larga sozinho: uma bateria **por tempo, 4:00**, com todos na mesma bateria (`MakeHeats` por tempo com pilotos = trilhos dá uma bateria só) e as regras padrão. Na tela aparece a roleta do sorteio (`.mm-sorteio`, ~3 s, para na pista escolhida). Depois vem a escolha do carro, que dura **20 s** (`MmCarWait`; no campeonato são 45). O host larga sozinho 10 s depois (ou no Enter dele), com a barra da largada, como no campeonato online. No fim, todos veem **Jogar de novo** (sai da sala e volta à fila com o mesmo tamanho e a mesma pista) e **Sair**. Não tem "Voltar ao lobby" nem "Encerrar campeonato": o botão de baixo vira "Sair da partida". Funciona no servidor Node e na Steam (veja abaixo).
- **Servidor** (`servidor.js`): `MM_SIZES [2,4,6,8]`, `MM_SECS 240`, `MM_RULES` (vmax 17, ramp 0,5, grip 43 — o mesmo padrão do `RaceSettings`; colisão, turbo, reslot 0,3, por tempo). A fila é `queues` (tamanho → entradas). As mensagens:
  - `mm {on, faixas, name, uid, track, hash, json}` entra na fila. Antes, o servidor tira o jogador de qualquer outra fila. O servidor recusa tamanho inválido, pista cujo JSON tem outro `faixas`, nome repetido na fila e quem já está numa sala. `on: false` sai da fila.
  - O servidor responde `mm {faixas, n, need, tracks, mmq}` a todos da fila (`faixas 0`: fora). `mmq` traz quantos esperam em cada fila e também vai no `rooms` (a lista de salas).
  - Fila cheia (`mmMatch`): os primeiros n jogadores entram na sala nova (`enter`, que manda `joined`) e o servidor chama `launch`, o mesmo do `start`, com `sorteio` de `crypto.randomInt` e mais `mm {tracks: [{name, by}], pick}` no `started`.
  - Cair ou sair tira o jogador da fila (`mmOut` no `leave`). Voltar de uma queda funciona como no campeonato (seção 41), pelo código da sala.
- **Steam** (`SteamTransport`, parte "Partida rápida"): a fila é um lobby público com limite de n membros e os dados `mm=n` e `state=fila`. Esse lobby fica fora da lista de salas, porque a lista pede `pub=1`, e o número de cada fila sai de `SearchMatch(0)`.
  - **Entrar:** `SearchMatch(n)` filtra por `state`, `mm` e vaga. O jogador entra no primeiro lobby que der certo. Se nenhum der, cria um (`CreateMatch`).
  - **Na fila:** cada membro grava `mmt` (nome da pista) e `mmh` (hash) nos dados dele e manda o JSON da pista ao dono por mensagem direta (`mmjson`). Se o dono mudar, manda de novo.
  - **Sorteio:** com a fila cheia, o dono larga. O sorteio é uma conta que todos podem refazer: `MatchSeed` = FNV-1a dos pares `SteamID:hash` em ordem, e pista = `seed % n` sobre os membros em ordem de SteamID. Assim o dono não escolhe a pista. Se a sorteada não tiver o tamanho certo, vale a próxima da lista. O `seed` também é o `sorteio` das baterias.
  - **Corrida em andamento:** quem acabou de entrar e encontra `state=racing` no próprio lobby espera a largada (`mmPending`) em vez de sair. Essa corrida aparecia no teste: a fila enchia com o 4º jogador, o dono largava antes de a entrada dele terminar, e o 4º saía para criar outra fila.
- **Unity:** `RaceController.Match.cs` tem o cartão, a fila, o relógio, a roleta e o "Jogar de novo". As outras peças:
  - `NetRoom.mm`, `NetMM`/`NetMMTrack` e os campos `n`, `need`, `tracks` e `mmq` no `NetMsg`;
  - `MmRoom` muda o prazo do carro (`CarPickWaitNow`), os botões do fim (`DrawOnlineActs`) e o sair (`OnlineQuit` sai sem encerrar);
  - `OnlineClient.Protocol = 5`.
  - Ficam guardados em `PlayerPrefs` (`autorama.mm.tamanho`, `autorama.mm.pista`).
- **Teste:**
  - `npm test`: 11 verificações novas (tamanho inválido, pista de outro tamanho, 3 de 4 com as pistas, `mmq` na lista, sair, nome repetido, fila cheia larga com 4 por tempo 4:00 e o mesmo sorteio para todos, fila de 2 com 1 não larga, quem largou sai da fila, desconectar tira da fila) e todas as antigas.
  - `OnlineSmokeTest` contra o servidor: tudo ok.
  - `script eval`: o `JsonUtility` lê o `started` com `mm` (pista sorteada certa, `room.mm` verdadeiro; sem `mm`, a lista vem vazia e o `pick` −1). `MakeHeats(n, 1, n, true)` dá uma bateria com os n pilotos, para 2, 4, 6 e 8.
  - Steam: a contagem das filas chega numa mensagem própria (`mmq`), numa segunda busca feita no `Pump` seguinte à lista de salas. Fazer a segunda busca dentro da resposta da primeira, ou mandar a lista de novo com a contagem, quebrava o `SteamTransportTest` (ele lia a lista velha).
  - Steam com o mundo falso (`FakeLobbyHub`, `script eval`, 5 jogadores): o 1º põe uma pista de 2 na fila de 4 e um fica sozinho na fila de 2. Resultado: fila 3 de 4 com `[T0,T1,T2]`, `mmq [1,3,0,0]` e nenhuma sala na lista. O 4º enche a fila e os 4 recebem `joined` (`room.mm`) e o mesmo `started`: pista T1, 240 s, mesmo `pick` e mesmo `seed`, JSON de 4 trilhos. O sozinho não larga.
  - `SteamTransportTest` inteiro, com o mundo falso e a Steam de verdade (Spacewar): 89 ok.
  - Recompilado sem erros. Não houve teste no modo Play nem na Steam de verdade.
- **Ainda não tem:** fila por nível e conferência do resultado por todos. O Elo veio na seção 89.

### 62.1 Duas filas que nunca se acham (Steam)

- **Problema (teste real, dois jogadores):** os dois ficaram procurando e nunca se encontraram. Quem entra na fila procura uma vez só, ao entrar. Se os dois procuram quase juntos, nenhum vê o lobby do outro (ele ainda não existe ou ainda não aparece na busca da Steam), cada um cria o seu e fica sozinho para sempre.
- **Correção (`SteamTransport.MatchMerge`):** o dono de um lobby de fila com 1 pessoa procura de novo a cada `MergeEveryMs` (4000 ms). Achou outra fila do mesmo tamanho com vaga e com mais gente, ou com 1 pessoa e código (`code`) menor que o seu, sai do seu lobby e entra nela (`TryJoinMatch`; se a entrada falhar, cria outra fila). Com o desempate pelo código, de dois sozinhos só um muda.
- **Teste** (Steam falsa, `MergeEveryMs = 0`): dois jogadores pedindo a fila de 2 no mesmo quadro criaram 2 lobbies; depois os dois largaram juntos. Dois na fila de 4 ao mesmo tempo terminaram num lobby só, 2 de 4. `SteamTransportTest`: 89 ok. Ainda falta o teste com duas contas de Steam de verdade.

### 62.2 Vários tamanhos na mesma procura (protocolo 8)

- **O que faz:** os botões 2 · 4 · 6 · 8 do cartão viram caixas de marcar ("CARROS (MARQUE UM OU MAIS)"; pelo menos um fica marcado). A pista escolhida entra adaptada a cada tamanho marcado. Larga a primeira fila que encher. Na fila, o título mostra a fila mais perto de encher e a linha "Na fila de 2, 4 carros: larga a primeira que encher". Fica em `PlayerPrefs` `autorama.mm.tamanhos` (máscara: bit i = `MmSizes[i]`; sem ela, vale o `autorama.mm.tamanho` antigo).
- **Mensagem:** `mm {on, name, uid, elo, eloj, opts: [{faixas, name, hash, json}]}`, uma pista por tamanho (`NetOut.opts`, `NetStage`). Sem `opts`, vale o `faixas/track/hash/json` de antes. Resposta: `mm {faixas, n, need, tracks, sizes, mmq}`, em que `faixas` é a fila mostrada e `sizes` são todas as filas em que o jogador está (`NetMsg.sizes`).
- **Servidor Node:** o jogador entra em todas as filas marcadas (`c.mm` é a lista). O servidor recusa tamanho repetido, pista de outro tamanho e nome repetido em qualquer uma delas. A fila mostrada é a que tem mais gente (empate: a menor). Quando uma fila enche, `mmMatch` tira cada um do grupo das outras filas (`mmOut`) antes de entrar na sala. O `mmq` conta o mesmo jogador em cada fila em que ele está.
- **Steam:** um jogador só fica em um lobby por vez, então fica numa fila só.
  - **Entrar:** `SearchMatch(0)` e `MatchOrder`: as filas dos tamanhos marcados com vaga, da mais cheia para a mais vazia (empate: a menor). Se não houver nenhuma, cria a fila do **menor** tamanho marcado. `UseSize` troca a pista (`mmTrack/mmHash/mmJson`) para a do tamanho do lobby.
  - **Dados do lobby:** o dono grava `mms` ("2,4"), os tamanhos que ele aceita (`LobbyRoomInfo.mms`).
  - **Juntar dois sozinhos** (`MatchMerge`, agora em todas as filas marcadas): vai para uma fila com mais de 1, ou para a de um sozinho que não aceita o meu tamanho. Se os dois se aceitam, vão para a fila menor (empate: o código menor).
  - **Limite:** quem marcou 2 e 4 e está na fila de 4 com outro jogador não larga com alguém que chegar só na de 2.
- **Teste:** `npm test` com 5 verificações novas (um jogador em duas filas, `mmq [1,1,0,0]`, tamanho repetido recusado, 2 de 4 com quem marcou 2 e 4, a fila de 2 enche e larga com a pista de 2, quem largou sai da outra fila) e todas as antigas. `Editor/PartidaRapidaTeste.cs` (`script eval 'Autorama.PartidaRapidaTeste.Run(); return Autorama.PartidaRapidaTeste.Last;'`, Steam falsa):
  - A (2 e 4) abre a fila de 2 e C (só 2) entra e larga;
  - A (2 e 4) sozinho na fila de 2 vai para a fila de 4 de B (só 4) e entra com a pista de 4;
  - B volta marcando 4 e 2 e entra na fila de 2 de A.

  Tudo ok. `SteamTransportTest`: 89 ok. `OnlineSmokeTest`: 67 ok. Recompilado sem erros. **Não testado:** o cartão no modo Play e a Steam de verdade.

### 62.3 Sorteio da pista na Steam (sempre o mesmo jogador)

- **Problema (teste real):** a pista sorteada era sempre a do mesmo jogador. O `MatchSeed` terminava em `| 1`, então a semente era sempre ímpar. Com 2 na fila, `seed % 2` dava sempre 1 (o SteamID maior). Com 4, 6 ou 8, só os índices ímpares saíam. Mesmo sem o `| 1`, o bit de baixo do FNV-1a depende só da paridade dos caracteres, e os mesmos amigos com as mesmas pistas davam sempre o mesmo resultado.
- **Correção** (`SteamTransport.MatchSeed(ids, hashes, code)` e `MatchPick`):
  - o código do lobby entra na conta, e ele muda a cada fila;
  - uma mistura final (fmix32 do MurmurHash3) espalha os bits;
  - a posição sai dos bits de cima: `(seed · n) >> 31`;
  - a semente nunca é 0.

  Todos continuam fazendo a mesma conta, e o dono continua sem escolher. O servidor Node já usava `crypto.randomInt` e não mudou.
- **Teste** (`PartidaRapidaTeste`, 4000 sorteios com IDs e códigos aleatórios): com 2, saiu 2001 × 1999. Com 4, saiu 1016, 1002, 981 e 1001. Com 8, saiu entre 472 e 523 para cada posição. Os mesmos dois amigos com as mesmas pistas, em 200 filas: 96 × 104.

## 63. Cruzamento de retas no chão (em +)

Duas retas podem se cruzar no mesmo nível, como no 8 sem ponte. Não é peça nova: os ids e o JSON não mudam, e só
deixa de marcar sobreposição. Pistas e recordes salvos continuam iguais.

- **Regra** (`TrackLayout.FlatCrossings`): conta a **linha reta inteira**. Retas comuns seguidas, no mesmo rumo e
  emendadas, são uma linha só (a largada entra; não entram cruzamento X, salto nem loop; todas planas e no chão, sem
  rampa, `!High`). Duas linhas se cruzam a pelo menos `CrossMinAngle = 30°`, com o ponto a pelo menos
  `CrossEnd / sen(ângulo)` das pontas de cada linha (`CrossEnd = 0,5`, meia largura: o quadrado do cruzamento fica dentro
  da linha). Uma vizinha (curva) que encoste na outra linha continua dando sobreposição, porque não faz parte do par.
  O `Analyze` pula os pares de peças das duas linhas (`InCross`); qualquer
  outra sobreposição continua valendo.
  - Antes a regra era por peça: o cruzamento na emenda de duas retas (curta + curta) ou perto da ponta de uma reta
    curta, mesmo com reta seguida, era recusado.
- **Malha** (`TrackPieceView`): as peças da linha que vem antes na lista somem no quadrado de cada cruzamento (lista `cuts`, vários por peça; meia
  largura `(0,5 + 0,5·|cos|) / sen`). A outra passa inteira, com as fendas de verdade, e a peça dela onde cai o ponto ganha as fendas da de
  baixo pintadas por cima (`PaintCross`: faixas escuras, 0,002 acima).
- **Batida** (`RaceSim.CollidePair`): a colisão já era pela pose dos carrinhos. Se os dois estão no trilho e com rumos
  a mais de `CrossHitAngle = 30°` um do outro, não é raspar: é choque com troca de impulso (`Impulse`). A parte de lado
  vira derrapagem (`HitSlip + lado · HitSlipSide`) e, rápido, tira da pista. A IA não espera o outro passar.
- **Q:** percorre a pista com o cruzamento, mas a busca não cria cruzamento (os obstáculos seguem iguais).

Mais permissivo (16/11/2026; antes: 40°, `CrossEnd 0,92`, sem largada, um corte só por peça). Teste (`script eval`):
reta comprida, largada, reta curta, 3 curvas longas à direita, reta comprida: a última cruza a largada a 90° no ponto
(5,5; 0); 1 cruzamento, 0 sobreposições.

Teste (`script eval`): largada, reta comprida, 3 curvas longas à esquerda, reta comprida (cruza a primeira a 90°, no
ponto 1,5 dela e 2,5 da outra), 2 curvas longas à direita: sem sobreposição. O Q fechou com 5 peças, ainda sem
sobreposição. 5 corridas de 60 s de IA (qualidade 50 a 94), batida ligada: pista de 2, 85 voltas, 2 batidas, 1 saída;
pista de 4, 120 voltas, 4 batidas, 2 saídas.

Teste da linha inteira (mesmo 8, trocando a reta comprida de baixo): curta + curta (cruza a 0,5 da emenda), curta +
curtinha + curtinha e curtinha + curta + curtinha foram aceitos (antes, os três davam sobreposição); o cruzamento X
continua recusado. Não testado em Play: a malha do cruzamento vista no jogo.

## 64. Guardar as pistas do campeonato online

- **O que faz:** quem está num campeonato online, ou numa partida rápida, recebe na largada o JSON de todas as pistas. Até aqui elas só serviam para correr. Agora a tela da corrida online tem a seção **Pistas do campeonato**, entre o placar e o botão de sair. Ela lista cada pista uma vez só, com o botão **Salvar**, que guarda a pista na biblioteca (`TrackLibrary.Save`). Se já existir uma pista com o mesmo nome, a nova ganha " (online)" no fim. A pista que já está na biblioteca aparece como "já está na sua biblioteca", com o botão "Guardada" desligado.
- **Como sabe que já tem:** compara a identidade (`Champ.TrackHash`) de cada pista da biblioteca, adaptada ao tamanho do campeonato (`Adapted(e.save, C.faixas)`), com o `hash` da etapa. A pista é guardada já no tamanho do campeonato. O nome da etapa chega com o `Safe` (o `<` seguido de um caractere invisível); o `SaveRunTrack` tira esse caractere antes de gravar.
- **Agora sozinho (64.1):** não há mais botão. Na largada (`BeginOnlineRun` → `DrawRunTracks`), cada pista que ainda não está na biblioteca (pela identidade acima) é guardada sozinha, e um aviso diz quantas entraram ("2 pistas novas na sua biblioteca."). A que já está não é gravada de novo nem duplicada: a lista mostra o nome que ela tem na biblioteca e "já estava na sua biblioteca". Os recordes não dependem do arquivo da pista: vão pela identidade em `recordes.json` (`HeatRecords`, seção 39), então só mudam quando o tempo é melhor. Se outra pista (identidade diferente) já usa o nome, a nova vira "Nome (online)", depois "Nome (online 2)", e assim por diante, sem sobrescrever.
- **Código:** `DrawRunTracks` e `SaveRunTrack` em `RaceController.Online.cs`, `oRunTracks` montado em `BuildOnlineUI` e desenhado no `BeginOnlineRun`.
- **Teste** (`script eval`): oval adaptado para 4 trilhos, mandado pela rede (JSON) e guardado: os dois dão `fe737c81`. O oval de 2 continua `a34f4cb9`. Recompilado sem erros; não houve teste no modo Play.

## 65. Steam por padrão, rede e lista de teclas nas Opções

- **O que faz:** o jogo abre já ligado e conectado à Steam (`OnlineBoot`, chamado logo depois de `BuildOnlineUI`: `SteamToggled(oSteam.value, false)` e `WhenConnected`). O padrão de `autorama.online.steam` passou de 0 para **1**. Se a Steam estiver fechada, o toggle fica desligado nesta sessão, mas a escolha salva não muda (`remember = false`); só desligar à mão grava 0.
- **Rede nas Opções:** o toggle "Jogar pela Steam" e o endereço do servidor Node saíram da aba Online e foram para a tela de Opções do menu inicial (seção **JOGO ONLINE**, em `netOpts`). O endereço fica desligado com a Steam ligada. Dentro de uma sala o toggle fica desligado. A aba Online mostra só uma linha (`oVia`): por onde se está jogando e que se muda em Opções.
- **Todas as teclas:** a tela de Opções ganhou **TODAS AS TECLAS** (`AllKeys` em `RaceController.cs`): construtor (paleta 1–0, T, X, B, G, H, U, D, K, L, J; F, E, R, Q, Delete, Backspace, Ctrl+Z/Y, Esc, clique), câmera e tela (roda, botões do mouse, V, C, Tab, 1–4 na corrida) e corrida (Enter/Start, P, F1, F2, Esc). As do carrinho continuam nos botões trocáveis acima. Mudou um atalho, mude a lista.
- **Tela:** o conteúdo do cartão virou `ScrollView` (`.keys-scroll`; `.keys-card` com `max-height: 92%`); o botão Fechar fica fora da rolagem.
- **Teste:** recompilado sem erros. Não houve teste no modo Play.

## 66. Marcador da meia aceleração (arrastar · ← →)

A tecla de meia (S no jogador 1) acelerava sempre até `RaceSettings.halfGas` (60%). Agora cada trilho tem o seu limite, mudado na hora, na corrida, no campeonato e no online:

- **Marcador** na barra ACELERAR de cada jogador (linha + ▲, classes `half-mark`, `half-line`, `half-tri` no `Construtor.uss`), na posição do limite. Arrastar move o limite; o clique no marcador não acelera o carro (`StopPropagation`).
- **Teclas** meia − / meia + (`Controles.Acao.MeiaMenos`/`MeiaMais`, trocáveis nas Opções): ← · →, I · O, PgDn · PgUp, 4 · 7 do numérico. Passo de 5%. Para as setas ficarem com o jogador 1, o turbo do jogador 3 passou de → para Ctrl direito.
- Constantes em `RaceController`: `HalfMin 10`, `HalfMax 95`, `HalfStep 5`. `halfPct[k]` por trilho (0 = ainda no padrão, `set.halfGas`); `HalfOf(k)`, `SetHalf(k, v)`, `HalfKeys`. Mexer no slider "Meia aceleração" das opções leva todos os trilhos para o novo valor.
- `Controles.Acoes` passou de 4 para 6. Teclas salvas com 3 ou 4 ações continuam; as novas entram com o padrão (ficam sem tecla se a padrão já estava em uso).
- O texto da barra mostra o limite no lugar do ½ (`ACELERAR A · 60% S`) e muda junto (`SetHalf` refaz o `GasLabel`); o marcador fica atrás do texto, meio transparente. Dos lados do ▲ ficam as teclas de meia − e meia + do jogador (`← ▲ →`, `HalfTri`).
- O limite não é salvo entre sessões; não mexe na física (só no nível pedido pelo jogador).
- **Setas que não respondiam** (relato dos jogadores, no online). Não foi reproduzido. Foram corrigidas as causas possíveis:
  - **Foco da interface:** com um controle da tela focado (o slider "Meia aceleração", por exemplo), a navegação do UI Toolkit também usava as setas, e o callback do slider desfazia o valor. Agora, com a prova na contagem ou andando, `HalfFocusGuard` tira o foco a cada quadro (menos de campo de texto, para o chat).
  - **Online, o valor era do trilho:** o rodízio troca o trilho a cada bateria e o marcador voltava ao padrão. Agora o valor é de cada jogador deste computador (`localHalf`, `localLane` em `RaceController.OnlineRace.cs`) e vai junto para o trilho novo.
  - **Corrida livre e campeonato, com o turbo apertado:** o `GasLevel` não era chamado, e meia −/+ não respondia. Agora ele é sempre chamado.
  - **Teclado que não lê S e a seta juntos** (ghosting, comum em teclado barato): no controle, ◀ ▶ do direcional fazem meia − e meia + (`HalfPad`). No teclado, a saída é trocar a tecla nas Opções.
  - Recompilado sem erros; não visto no Play.

## 67. Pistas da carreira (gerador)

As pistas fixas do modo carreira ficam em `Assets/Autorama/Resources/Carreira/pistas/<id>.json` (em `Resources` para o jogo compilado ler com `Resources.Load`), no JSON de pista de sempre (mesmos ids de peça, mesma identidade de recorde). Quem as gera é `Editor/CareerTracks.cs`.

- **Como cada pista nasce:** um trecho escrito à mão (o "jeito" da pista) e o fechar sozinho (`TrackCloser.Close`) completa o circuito. Se a ponta fica presa em cima do começo, o gerador tira até 3 peças do fim e pede o Q de novo. Cada pista pode ter alternativas separadas por `|`: vale a primeira que fecha sem sobrepor (`TrackLayout.Analyze`: `closed` e sem `overlaps`).
- **Texto das peças:** código + lado (`e`/`d`) + altura (`^` sobe, `v` desce) + número (vão do salto ou raio da C). `R` reta curta, `L` comprida, `t` curtinha, `X` cruzamento, `x` cruzamento curto, `C` curva longa, `M` meia curva, `B` longa inclinada, `b` curta inclinada, `U` curva em C, `O` loop, `J` salto. Ex.: `"L J2 L Bd Bd"`.
- **Mesa:** justa, com 2 células de margem; a largada anda só células inteiras (continua na grade).
- **Cuidado:** o cruzamento é a troca de faixa (uma reta), não um cruzamento de pistas. Um "oito" de chão sobrepõe; um oito precisa de ponte (`L^ t Lv`).
- **Rodar:** `script eval 'return Autorama.CareerTracks.Gerar("garagem");'` (prefixo do id; vazio = todas). Uma pista leva de 1 a 60 s por causa do Q: a geração inteira passa do tempo do `script eval`, então rode por região ou por pista.

Peças por região (o Q só pode pôr peças planas ou inclinadas, conforme `inclinada`):

| Região | Faixas | Pistas | Peças | Volta (células) |
|---|---|---|---|---|
| Garagem | 2 | 9 | reta, curva longa, meia curva | 28 a 53 |
| Clube | 4 | 10 | + ponte, cruzamento, curvas inclinadas | 36 a 60 |
| Regional | 6 | 11 | + curva em C, salto vão 1 | 43 a 61 |
| Nacional | 8 | 13 | + loop, salto vão 2 e 3 | 40 a 85 |

No mundo a pista larga é `Scale` vezes maior e a velocidade × √escala (seção 25.5c): a mesma volta em células dura √escala vezes mais. Por isso o número de células cresce pouco entre as regiões, e a dificuldade vem das peças novas.

## 68. Modo carreira: base (fase 1)

Aba **CARREIRA** no painel (e na tela inicial). Por enquanto uma lista de nós da região; o mapa vem na fase 2. Acompanhamento em `docs/carreira.html`.

**Arquivos**
- `Scripts/Career/CareerData.cs`: `CareerDef` → `RegionDef` → `NodeDef` → `Objetivo`; `ResultadoCorrida`; `CareerSave`/`NodeSave`; e `Career` (estático, sem cena): `Avaliar`, `Record`, `NodeOpen`, `RegionOpen`, `Load`/`Save`.
- `Resources/Carreira/carreira.json`: a definição (vem no jogo). `Resources/Carreira/pistas/<id>.json`: as pistas (seção 67).
- `Scripts/Race/RaceController.Career.cs`: a aba, a corrida a partir de um nó e as estrelas no fim.
- `Editor/CareerCalib.cs`: melhor volta da IA sozinha numa pista (`CareerCalib.Laps("garagem-2", 50, 75, 100)`), base dos tempos do relógio.
- Progresso: `persistentDataPath/autorama/carreira-1.json` a `carreira-3.json` (3 saves).

**Nó** (`NodeDef`): `tipo` (`corrida` ou `relogio`; depois `desafio`, `construtor`, `rival`, `campeonato`), `depois` (abre quando **qualquer** um deles tem 1 estrela; vazio = aberto), `pista`, `voltas`, `ia` (1–100), `adversarios`, `turbo` (no relógio sempre desligado) e 3 `estrelas`.

**Objetivos** (`Objetivo.tipo`, `valor`): `posicao` (chegar até a posição), `semSair` (no máximo `valor` saídas), `semTurbo`, `volta` (melhor volta até `valor` s), `tempo` (prova até `valor` s). Sem terminar, só `volta` pode valer.

**Estrelas:** a 1ª é concluir; sem ela, zero. A 2ª e a 3ª valem cada uma por si (`Career.Avaliar`). `Career.Record` guarda o máximo de estrelas, a melhor posição e a melhor volta, e devolve só as estrelas novas.

**Abertura:** nó aberto pela regra de `depois`; o tipo `rival` também pede `RegionStars ≥ estrelasRival`. Região aberta: a 1ª, ou a anterior com o último nó (o campeonato) com 1 estrela.

**A corrida:** o jogador é o carro 0; os carros 1..`adversarios` são a IA com a qualidade `ia`; os outros trilhos ficam vazios. `sim.set` é montado do nó (voltas e turbo) com o resto dos ajustes da corrida livre (`vmax`, `ramp`, `grip`, colisão, recolocar, meia). Carro sempre no ajuste padrão (o cartão "Carro" entra depois). Sem fantasma na carreira (`GhostFree`). `CareerTick`, a cada quadro: anota se o carro 0 usou o turbo, zera tudo na contagem de uma prova nova e, ao fim (`Phase.Done`), avalia, salva e mostra `★★☆ +1 estrela nova!`. Posição pelo `Order()`.

**Garagem (fase 1):** 5 nós, todos com 2 faixas (1 adversário).

| Nó | Tipo | Pista | Voltas | IA | ★ · ★★ · ★★★ |
|---|---|---|---|---|---|
| garagem-1 Primeira Volta | corrida | garagem-1 | 3 | 25 | terminar · vencer · sem sair |
| garagem-2 Reta da Bancada | relógio | garagem-2 | 3 | — | volta 4,70 · 4,25 · 3,95 s |
| garagem-3 Feijão | corrida | garagem-3 | 4 | 40 | terminar · vencer · sem turbo |
| garagem-5 Cotovelo | corrida | garagem-5 | 5 | 50 | terminar · vencer · até 1 saída |
| garagem-6 Serpentina | relógio | garagem-6 | 3 | — | volta 6,35 · 5,75 · 5,35 s |

Ramos: o 3 e o 5 abrem com o 2; o 6 abre com o 3 **ou** o 5. Tempos do relógio: ouro = melhor volta da IA 100 sozinha, prata × 1,07, bronze × 1,18 (IA 100: garagem-2 3,98 s, garagem-6 5,38 s). A IA tem ruído: 30, 50 e 75 dão quase o mesmo tempo, então a calibração por qualidade fica para a fase 3.

**Teste:** `Avaliar` e `NodeOpen` por `script eval` (perdeu 1, venceu 2, venceu sem sair 3, não terminou 0; relógio 4,0 s = 2, 3,9 s = 3). No Play, com a IA 90 no lugar do jogador no garagem-1: venceu em 10,60 s, volta 3,47 s, ★★★, `carreira-1.json` gravado (apagado depois do teste).

As abas passaram a ter letra de 8 px, porque com cinco os nomes se encostavam.

## 69. Carreira: telas próprias e mapa 3D (fase 2)

A carreira saiu do painel lateral (a aba CARREIRA da seção 68 não existe mais; as abas voltaram a 4, com letra de 10 px). Entra só pelo menu inicial (`Mode.Career`). Tudo da seção 68 por baixo continua igual: dados, estrelas, abertura, saves.

**Fluxo** (`RaceController.Career.cs`, `enum KScreen { Saves, Map, Race, Result }`): Save → Mapa → (cartão) → Corrida → Resultado → Mapa.

- **Camada:** `kLayer` (`.k-layer`, tela cheia) dentro de `panel.Root`. Ao entrar, `BuilderPanel.HideChrome(true)` esconde o painel, o botão de mostrá-lo, as réguas e o selo da vista 3D (`chromeHidden`); ao sair (`ModeChanged` para outro modo → `CareerLeave`), volta tudo e a câmera volta à inclinação de antes. `SidePixels` passa a dar 0 com o painel escondido.
- **HUD da corrida:** `RaceUI` = fora da carreira, ou nas telas Race e Result. Placar de cima, controles, minimapa, menu da câmera e etiquetas só aparecem com ele. `CareerSteps`: a simulação só anda na prova (sem a pausa do Esc) e no resultado. O aviso e a janela de resultado da corrida livre não aparecem na carreira (`UpdateTop`), e `SideForPhase` não mexe no painel.
- **Save:** 3 cartões (`.k-save`) com a região mais longe aberta e as estrelas de todas as regiões; Esc volta ao menu inicial.
- **Mapa 3D:** a pista `mapa-<região>` (`Resources/Carreira/pistas`, gerada por `CareerTracks`, 2 faixas: `mapa-garagem` 22 peças e 87,6 células; `mapa-clube` 93,4; `mapa-regional` 92,0; `mapa-nacional` 109,8) aparece na mesa com a câmera `Atual`, `SetTilted(true)` (a vista inclinada do construtor, `TopDownCamera.SetTilted`) e `SetDistanceScale(1)` (sem o zoom da corrida das Opções, que deixava a câmera a 40%). Enquadra de novo nos 5 primeiros quadros (`kFrame`), porque a mesa se monta depois.
  - **Pinos:** um por prova, em `Total·(i+0,5)/n` ao longo do trilho do carro 0, 1,1 célula para a esquerda do sentido; haste (cilindro 0,08 × 0,5) e disco (0,5, ou 0,75 no rival/campeonato), com o material `theme.support`. Cores: cinza fechado, branco aberto, verde com estrela, dourado com 3, vermelho rival aberto. O escolhido pulsa (±15%, 5 rad/s). Rótulo (`.k-pin`, um `Button`) com nome e estrelas, posto em cada `TopDownCamera.Moved` por `WorldToScreenPoint` → `ScreenToPanel`.
  - **Carrinho:** o carro 0 sozinho, sem simulação: `MapCarTick` leva `cars[0].s` até o pino escolhido pelo lado mais curto, a 10 células/s (`v = 6` para as rodas girarem).
  - **Barra de cima** (`.k-top`): ◀ Saves, região com ◀ ▶ (só regiões abertas; as que não existem no `carreira.json` dão aviso) e ★ da região.
  - **Cartão** (`.k-card`, à direita): minimapa (`TrackThumb`), tipo, voltas, adversário (`IA 40`), os 3 objetivos, o seu melhor e Correr / Fechar.
  - **Teclas:** ← → (ou ↑ ↓) andam entre as provas abertas; Enter abre o cartão e, com ele aberto, corre; Esc fecha o cartão ou volta aos saves. Clicar num pino abre o cartão; clicar de novo, corre.
- **Corrida** (`CareerRun`): monta `sim.set` e os carros do nó (como na seção 68), câmera das Opções (`ApplyCameraSettings`) e já larga. Objetivos ao vivo no canto (`.k-obj`): ✓ cumprido, ✗ perdido, ↑ na posição pedida agora, … em aberto (só redesenha quando muda). Esc: pausa com Continuar · Reiniciar · Voltar ao mapa.
- **Resultado:** 1,2 s depois da bandeirada (`kDoneT`). Estrelas uma a uma (300 ms + 400 ms cada), fogos com 3, a posição e o tempo (no relógio, a melhor volta), estrelas novas, ✓/✗ por objetivo e "Abriu: …" (as provas cuja única porta era esta e que ganharam a 1ª estrela agora). Correr de novo · Mapa (Esc) · Próxima prova (Enter: a 1ª aberta sem 3 estrelas, com o cartão aberto).

**Teste (Play, `script eval` com `EditorApplication.Step`):** mapa da Garagem com 5 pinos e o carrinho no Feijão; câmera a 30,7 de distância para a mesa de 28×16 depois da correção da escala; prova do Feijão com a IA 90 no lugar do jogador: 1º lugar em 15,90 s, ★★★, tela de resultado. O save 1 do jogador foi copiado antes e restaurado depois. Com o editor avançando quadro a quadro, o `schedule` da UI (estrelas uma a uma) não roda; no jogo, roda.

## 70. IA da carreira: mestres, salto e calibração (fase 3)

**Medida** (`Editor/CareerCalib.cs`, sem cena): `Race(pista, qualidade, provas, voltas)` = média de provas da IA sozinha com semente fixa (tempo, melhor volta, saídas); `Table(pista, qualidades…)`; `Optimal(pista)` = volta do piloto do `SetupCalib` (agora com `SetupCalib.Faixas`, antes sempre 2); `Clock(pista)` = os três tempos do relógio. Uma corrida só não diz nada: a IA sorteia a coragem a cada 1,2 s. Na média, da IA 1 à 100 a prova fica ~18% mais rápida, crescente, sem saídas (garagem-3: 23,51 → 19,14 s; garagem-5: 32,31 → 27,03 s).

**O problema:** o piloto ótimo é 15–20% mais rápido que a IA 100 (garagem-1: 2,77 contra 3,22 s; o jogador do save 1 fez 2,77). Subir a coragem acima de 100 quase não ajuda (IA 140: garagem-3 3,54 s): a IA solta o botão para frear e o acelerador recomeça do zero.

**Mestres (qualidade 101–150, `RaceSim.AiMaxSkill = 150`, só a carreira usa):**
- Nunca soltam o botão: abaixo da velocidade pedida, gatilho 100%; um pouco acima, a fração que segura a pedida (`need / (vmax·Speed·Top)`); derrapagem > `AiMasterSlip = 0,6` ou acima de `need × AiMasterBand (1,03)`: gatilho 1% (freia). A derrapagem é olhada antes de tudo: na curva inclinada longa a velocidade "permitida" passa da máxima do carro (antes, o mestre 150 saía 2 vezes por volta nas Bd Bd).
- Coragem `1,15 × Lerp(AiMasterLo 0,85, AiMasterHi 1,06, (q − 100)/50)`: a 101 anda como a 100, e o topo fica abaixo de 1,25 (acima disso o código lê como o "erro" de propósito da IA: salto rápido demais, curva em C sem frear).
- `AiSpread`, `AiMiss` e `AiReslotDelay` param no valor da 100. **De 1 a 100 a IA é a mesma de antes**, menos a chegada ao salto (abaixo).

| pista (voltas de 3–5) | IA 100 | 125 | 150 | ótimo |
|---|---|---|---|---|
| garagem-3 (volta) | 3,74 | 3,43 | 3,30 | 3,23 |
| garagem-5 (volta) | 5,30 | 4,88 | 4,74 | 4,36 |
| nacional-1, loop (prova 3 voltas) | 35,1 s | 33,2 s | 32,9 s | — |
| nacional-6, ponte e loop | 24,9 s | 23,8 s | 23,6 s | — |

Sem saídas nos mestres (até 0,4 por prova).

**Salto (correção, vale para toda IA):** chegando na rampa acima da velocidade pedida, a IA punha o gatilho em 1% e, até ele voltar a 100%, perdia embalo: na pista de 2 trilhos decolava a 6,6–6,9 com o vão 3 pedindo ~9 e caía sempre (IA 100: 140 quedas por prova no vão 3, 199 no vão 2; na pista de 8, a IA 100 nem terminava a nacional-4). Agora põe o gatilho na fração que segura a velocidade pedida. Depois: 0 a 0,3 queda por prova em 2, 4, 6 e 8 trilhos com os vãos 1, 2 e 3 (nacional-4, nacional-2, regional-2; IA 40 e 100). Quem cai ainda volta `JumpBack = 2` antes da rampa e consegue passar (quedas forçadas na nacional-4: 13 voltas em 90 s no trilho de 2).

**Calibração por região** (qualidade da IA nos nós de corrida):

| Região | IA |
|---|---|
| Garagem | 30 → 75 |
| Clube | 75 → 105 |
| Regional | 100 → 130 |
| Nacional | 125 → 150 |

**Relógio:** bronze = melhor volta média da IA 90, prata = do mestre 125, ouro = piloto ótimo + 4%. Garagem: garagem-2 4,04 · 3,56 · 3,47 s; garagem-6 5,38 · 4,86 · 4,51 s. Corridas: garagem-1 IA 30, garagem-3 IA 55, garagem-5 IA 75.

## 71. Carreira: desafios e rival (fase 4)

**Desafio** (`tipo: "desafio"`): uma corrida com `regras` (`NodeDef.regras`, somam-se; `NodeDef.Has`). Aplicadas em `RunHeat` e em `CareerTick` (só na prova da carreira):

| regra | o que faz | campos |
|---|---|---|
| `molhada` | aderência × `Career.Wet = 0,8` (`sim.set.grip`; a IA usa o mesmo grip, então se adapta) | — |
| `carro` | o ajuste do jogador é imposto | `carro` (`CarSetup`) |
| `sobrevivencia` | mais de `limite` saídas: fora (`kOut`), a prova acaba como "não terminou" | `limite` (3) |
| `atrasada` | preso no grid (`v = 0`, `s = GridPos`) até `atraso` s depois da luz verde | `atraso` (2) |
| `turboLivre` | turbo ligado e o tanque de todos sempre cheio | — |

O cartão mostra cada regra (`Career.RegraTexto`, com ⚠), e os objetivos ao vivo ganham as linhas das regras (saídas x de limite, "você sai em 1,2 s", pista molhada).

**Rival** (`tipo: "rival"`): melhor de `baterias` (3) contra 1 IA com nome (`rival`), cor (`rivalCor`, `#RRGGBB`), carro (`rivalCarro`) e três falas (`rivalFrase` no cartão; `rivalVitoria` quando ele ganha a série, `rivalDerrota` quando perde). O nó só abre com `estrelasRival` na região (Garagem: 12 de 27).
- A cada bateria os dois **trocam de trilho**: depois do `StartRace`, nas baterias pares `cars[0].lane = 1` e `cars[1].lane = 0` (o jogador continua o carro 0, com as mesmas teclas).
- `CareerRun` começa a série (zera placar, saídas, turbo, melhor volta); `RunHeat` corre uma bateria; `Tally` soma a bateria e, quando alguém faz `baterias/2 + 1` ou acabam as baterias, fecha a série como um `ResultadoCorrida` com `vitorias`, `derrotas`, as saídas e o turbo somados e a melhor volta.
- Entre baterias, a tela de resultado mostra quem ganhou e o placar (`ShowHeat`): Próxima bateria (Enter) · Desistir (Esc).
- Objetivos novos: `serie` (vencer a série), `invicto` (vencer sem perder bateria). `semSair` conta as saídas da série toda.
- Na tela: o jogador vira "VOCÊ" e o rival tem nome e cor nos controles, no placar de cima, nas etiquetas e no carrinho (`CareerName`, `CareerColor`, lidos em `DrawPadHeads`).

**Garagem agora com 9 nós** (ordem no mapa): 1 Primeira Volta · 2 Reta da Bancada · 3 Feijão · **4 Chuva na Garagem** (desafio, `garagem-c3`, 4 voltas, IA 50, molhada + carro macio e pesado; abre com o 2) · 5 Cotovelo · 6 Serpentina · **7 Largada Atrasada** (`garagem-7`, 5 voltas, IA 60, atraso 1,5 s; ★★★ sem turbo; abre com o 6) · **8 Turbo Sem Fim** (`garagem-c2`, 5 voltas, IA 70, turbo livre + sobrevivência 3; abre com o 6) · **9 Tio Beto** (rival, `garagem-c1`, 4 voltas, IA 85, cor `#8B5A2B`, duro e pesado; abre com o 7 ou o 8 e 12 estrelas; ★ série · ★★ 2×0 · ★★★ sem sair).

**Teste (Play, save 3 de teste, apagado depois):** rival com o mestre 150 no lugar do jogador: bateria 1 trilhos 0/1 → 1×0; bateria 2 trilhos 1/0 → 2×0, fim, ★★★, "TIO BETO" no controle e a fala dele. Largada atrasada: em t = 1,0 s o carro ainda em `s = 0,75` (grid), `v = 0`. Turbo livre: tanques 1 e 1. Sobrevivência: 4 saídas → fora, 0 estrela. Molhada: grip 29 → 23,2; carro imposto "macio · pesado".

## 72. Carreira: construtor com restrições (fase 5)

Nó `tipo: "construtor"`: o jogador monta a pista no Construtor, com as regras da prova, e corre nela contra a IA do nó. Campos: `pecas` (ids permitidos; a largada sempre vale), `rampas` (pode subir e descer), `maxPecas` (sem a largada; 0 = sem limite), `exigir` (ids que precisam aparecer). Sem `pista`: a pista é a montada.

**Regras no Construtor:**
- `TrackBuilder.AllowedEntry` (função da entrada da paleta) e `TrackBuilder.MaxPieces`: `Add` recusa com aviso ("Esta peça não vale nesta prova." / "no máximo N peças"). `BuilderPanel.RefreshAllowed` apaga os botões das peças proibidas (a lista `paletteTiles`).
- `TrackCloser.Allowed` (função do id): a busca do Q só usa os movimentos permitidos (`searchOk`, calculado em `Start`, já com a troca para inclinada quando `preferBanked`). Se só a plana (ou só a inclinada) vale, o Q fecha com a que vale. Teste: ponta aberta pedindo inclinada, com só retas e curvas planas liberadas → fecha com `meia-curva, reta-curta, reta-comprida, curva-longa, curva-longa`.
- Quem decide é `Career.CheckBuild(nó, pista)`: devolve "" ou o motivo (monte a pista; passou do limite; peça que não vale; falta usar; feche o circuito; passa por cima). Ex.: garagem-1 na Oficina → "Falta usar: Meia curva."; garagem-3 → vale; clube-1 → "Curva longa inclinada não vale nesta prova."; nacional-c5 → "Passou do limite: 22 de 16 peças."

**Fluxo** (`RaceController.Career.cs`, "construtor"):
- Cartão: as regras (`BuildRules`) e **Montar pista** (ou **Remontar** + **Correr na minha pista**, quando já tem uma). Enter e o 2º clique no pino fazem o mesmo; `CareerRun` sem pista vai montar.
- `StartBuild`: guarda a pista do jogador (`builderStash` ou a do construtor) em `kUserTrack`, liga as travas, vai para `Mode.Build`, abre a pista montada antes (ou uma vazia no tamanho da região) com o nome "Carreira · <prova>" e mostra a caixa `.k-build` (no `panel.Root`, porque a camada da carreira some no Construtor). A cada 0,2 s (`BuildTick`, chamado no `Update`): "Peças: 9 de 16" e ✓ "A pista vale" ou o motivo.
- **Correr nesta pista** (`BuildDone`): checa; se vale, guarda em `kBuilt` (com as faixas da região e o nome "Carreira · <prova>"), `EndBuild` (solta as travas, devolve a pista do jogador ao construtor e ao rascunho) e volta para `Mode.Career`, que larga no **quadro seguinte** (`kRunNext`: o `OnMode` dá `sim.Reset()` depois de entrar na carreira). **Cancelar** volta ao mapa com o cartão aberto. Trocar de aba no meio também solta as travas e devolve a pista do jogador.
- No fim da prova a pista vai para `NodeSave.pista` (JSON) e para a biblioteca (`TrackLibrary.Save`, arquivo `carreira---<prova>.json`). Trocar de prova no mapa esquece a `kBuilt` (cada nó usa a sua).

**Garagem:** nó **Oficina** (`garagem-oficina`, depois da Reta da Bancada, ao lado do Feijão): retas (curta, comprida, curtinha), curva longa e meia curva, sem rampas, no máximo 32 peças, use pelo menos uma meia curva; 4 voltas contra a IA 55; ★ terminar · ★★ vencer · ★★★ sem sair. A Garagem tem agora 10 nós (30 estrelas; o rival continua com 12).

**Teste (Play, save 3 de teste apagado depois):** a carreira foi ao Construtor com 1 peça; a curva inclinada foi recusada, a reta aceita; com a garagem-3 carregada a caixa mostrou "Peças: 9 de 16 · ✓"; os botões das peças proibidas apagados. "Correr nesta pista" → Carreira, contagem; com o mestre 150 no lugar do jogador, ★★★, pista no save; a pista do construtor do jogador voltou igual (mesmo JSON). O teste gravou a pista na biblioteca com o nome dela ("Feijão", `feijao.json`); o arquivo foi apagado e o nome passou a ser sempre "Carreira · <prova>".

### 72.1 Oficinas mais livres

As oficinas travavam demais: lista fixa de peças, limite baixo (16 · 20 · 24 · 28) e duas peças obrigatórias. Agora:

- **Peças:** valem as de `pecas` **e** todas as que o jogador já abriu (`Career.PieceOk` pergunta também `Progresso.PieceOk`). Rampa vale se a prova deixa (`rampas`) ou se as rampas já estão abertas (`Career.RampasOk`, também no `TrackBuilder.RiseOk`). O Q usa a mesma regra (`TrackCloser.Allowed`). O cartão diz "… e as peças que você já abriu".
- **Limite** dobrado: Garagem 32, Clube 40, Regional 48, Nacional 56.
- **Obrigatória:** uma só, a peça da região: meia curva, curva longa inclinada, curva em C, loop.

```csharp
public static bool PieceOk(NodeDef n, string id, int rise) =>
    id == PieceCatalog.Start.Id || ((n.pecas != null && Array.IndexOf(n.pecas, id) >= 0 || Progresso.PieceOk(id)) && (rise == 0 || RampasOk(n)));
public static bool RampasOk(NodeDef n) => n.rampas || Progresso.Owns("rampas");
```

**Teste (`script eval`, saves do jogador com inclinadas, troca e rampas abertas; sem salto nem loop):** na Oficina da Garagem a inclinada e a reta com rampa passaram a valer; o loop não. `CheckBuild`: garagem-3 vale na Garagem; clube-1 vale no Clube (antes faltava o cruzamento); nacional-c5 vale na Nacional (22 de 56); regional-1 na Garagem → "Rampa de salto não vale nesta prova.". Q com as 5 últimas peças tiradas: garagem-3 fecha com 3 peças, clube-1 com 5, nacional-c5 com 5.

## 73. Carreira: campeonato da região (fase 6)

Nó `tipo: "campeonato"` (`Race/RaceController.CareerChamp.cs`): o mesmo modelo do campeonato offline (`Championship`, `Champ.MakeHeats`, `StageResults`, `Standings`, pontos 10-8-6-5-4-3-2-1 e +1 pela melhor volta, corte de 30 s depois do primeiro), só que montado pela carreira. Campos do nó: `etapas` (ids de pista), `pilotos` (`PilotoDef`: `nome`, `cor`, `ia` até 150, `carro`), `voltas`, `turbo`.

- **Montagem** (`NewChamp`): o jogador é o piloto 0 ("Você", vermelho); os pilotos IA vêm do nó; as etapas, das pistas (`Stage.data`); o rodízio com semente sorteada. Fica em `CareerSave.campeonato` (+ `campNo`) a cada bateria: dá para sair e **Continuar** depois (ou **Recomeçar**). Sem baterias = nenhum (o `JsonUtility` não grava null).
- **Baterias do jogador** (`RunChampHeat`): ele é sempre o carro 0, com as teclas dele, no trilho que o rodízio deu; os outros pilotos da bateria vão para os carros 1, 2… nos trilhos que sobram (`kLaneOf`, `kPilotOf`; os trilhos são trocados depois do `StartRace`, como no rival). Nome e cor de cada piloto no carro (`ChampName`, `ChampColor`).
- **Baterias sem o jogador** (`SimulateHeat`): corridas só de IA sem cena (um `RaceSim` à parte, a 60 Hz, até `Done`), gravadas na hora. `SimulateUntilPlayer` roda todas até a próxima do jogador.
- **Entre baterias** (`ShowChampHeat`): a chegada do jogador, a linha da bateria dele, as simuladas, a tabela (com vitórias) e a próxima etapa. Nos objetivos ao vivo: "Etapa x de y · você é Nº na tabela" (as estrelas valem a tabela final, então ficam em "…").
- **Fim** (`ChampOver`): posição na tabela, etapas vencidas e saídas do jogador viram o `ResultadoCorrida` (`posicao`, `etapas`, `etapasVencidas`); o campeonato sai do save; a tela final mostra a tabela e "Abriu: <região>" (ou que as próximas ainda estão sendo feitas).
- Objetivos: `posicao` (na tabela final) e `todasEtapas` (vencer todas).
- **Região seguinte:** `Career.RegionOpen` agora pede **★★ (campeão)** quando o último nó da região anterior é o campeonato. `Career.FaixasAbertas(save)` dá o maior número de faixas já aberto (para travar os tamanhos na corrida livre junto com a loja, na fase M; ainda não trava nada).

**Garagem:** **Copa Garagem** (`garagem-copa`, último nó, abre com o Tio Beto): etapas garagem-c1 (Oval), c2 (Gancho), c3 (Caracol), 3 voltas; pilotos Zé da Oficina (IA 60, azul), Lu Parafuso (IA 70, verde, motor curto e chassi leve), Tio Beto (IA 85, marrom, duro e pesado). 4 pilotos na pista de 2: 4 baterias por etapa, o jogador corre 2 (12 baterias, 6 dele). ★ pódio · ★★ campeão · ★★★ todas as etapas. Garagem: 11 nós, 33 estrelas.

**Teste (Play, save 3 de teste apagado depois; mestre 150 no lugar do jogador):** 2 baterias simuladas antes da 1ª do jogador; nela, o jogador no trilho 0 e o Tio Beto no carro 1, trilho 1. Depois da 1ª etapa: Você 11, Lu 8, Tio Beto 6, Zé 5. Final: 6 baterias do jogador, campeão com 33 pts (Tio Beto 22, Lu 20, Zé 15), 3/3 etapas, ★★★, o campeonato saiu do save. Na tela final os controles voltavam a "ROBÔ" (o campeonato já tinha saído do save): os nomes agora vêm do que acabou (`kFinalChamp`).

## 74. Moedas e Loja (fase M)

> **Substituída pela seção 78:** as moedas agora ficam no save da carreira e compram a garagem do carro. As peças de pista abrem direto pela carreira, e a Loja virou a tela Peças. O texto abaixo é histórico.

**Perfil** (`Scripts/Profile/PlayerProfile.cs`, `persistentDataPath/autorama/perfil.json`, um por computador, vale para os 3 saves): `moedas`, `compras` (ids dos itens), `tudo` ("Desbloquear tudo"), `ultimaPista`/`seguidas` (contra farm). Tudo em `Progresso` (estático): `P`, `Save`, `Changed`, `Owns`, `CanBuy`, `Buy`, `Earn`, `RacePay`, as travas e os preços.

**Desbloquear tudo:** `Progresso.Teste = true` mostra o botão na Loja; `All = Teste && P.tudo` libera todas as peças e tamanhos sem gastar nem apagar compras. No lançamento: `Teste = false` (o botão some e o desbloqueio deixa de valer).

**Loja** (`Progresso.Loja`; menu inicial › **Loja · ◎ N**; Esc fecha). Cada item é um grupo de peças com preço e a região da carreira que o abre para compra (a carreira abre, a moeda compra). Grátis: largada, reta curta, reta comprida, curva longa, meia curva.

| item | peças | preço | abre na região |
|---|---|---|---|
| `curtinha` | reta curtinha | 150 | Garagem |
| `rampas` | subida e descida (ponte) | 150 | Garagem |
| `troca` | cruzamento e cruzamento curto | 250 | Clube |
| `inclinadas` | curva longa e curta inclinadas | 400 | Clube |
| `curva-c` | curva em C | 500 | Regional |
| `salto` | salto de vão 1 | 600 | Regional |
| `loop` | loop | 1000 | Nacional |
| `salto-grande` | salto de vão 2 e 3 | 1200 | Nacional |

A região conta aberta se está aberta em **algum** save (`RegionReached`). Região que ainda não existe no `carreira.json` conta como aberta (hoje só há a Garagem: tudo está à venda, só pelas moedas).

**Travas** (`Progresso.ApplyGate`, ligadas no início e a cada mudança do perfil, `OnProfileChanged`):
- Construtor: `TrackBuilder.AllowedEntry = Progresso.EntryOk` (a peça e, com rampa, `rampas`); `SetRise` pede `TrackBuilder.RiseOk` e `SetGap` (vão 2 e 3) pede `TrackBuilder.GapOk` (`salto-grande`). A paleta apaga as peças que não são suas, com a dica "<item>: compre na Loja (N moedas)" (`TrackBuilder.LockTip`, `BuilderPanel.RefreshAllowed`).
- Q: `TrackCloser.Allowed = Progresso.PieceOk` (sem a curtinha, o Q fecha sem ela).
- Tamanhos: `Progresso.FaixasOk` nos botões de 4, 6 e 8 trilhos do construtor (`ChooseKind`) e da corrida livre: aberto quando a região que traz esse tamanho está aberta (região que não existe ainda: aberto).
- **Correr é sempre livre:** pista salva, recebida no online ou de campeonato com peça que você não tem corre normalmente; só não dá para colocar a peça. Carregar a pista no construtor também pode (as peças dela ficam; as novas seguem a trava).
- No construtor da carreira (seção 72), as regras da prova valem **no lugar** das compras (a peça da prova pode, mesmo sem ser sua); no fim, `EndBuild` → `OnProfileChanged` devolve as travas da Loja.

**Moedas:**
- Corrida fora da carreira (livre, campeonato, online; `CoinsTick` vê a passagem para `Done` em todo quadro, inclusive no online): o melhor carro de gente desta máquina ganha `10 + 5 × carros atrás dele`; online × 1,5; a partir da 4ª corrida seguida na mesma pista (`TrackHash`), metade. Aviso "+N moedas (◎ total)".
- Recorde de volta da pista no campeonato offline: +50 (no aviso do recorde).
- Carreira (`CareerCoins`, em `Finish`): cada estrela **nova** de um nó paga uma vez: 50 (1ª), 75 (2ª), 100 (3ª); rival vencido pela 1ª vez +300; campeão da região pela 1ª vez +500 · 800 · 1200 · 2000 (Garagem, Clube, Regional, Nacional); e +10 pela corrida (contra farm, por nó). A tela de resultado mostra "+N moedas · ◎ total"; o mapa, as moedas ao lado das estrelas.
- Garagem completa, da 1ª vez: 11 nós × 225 = 2475 + 300 (Tio Beto) + 500 (campeão) + 10 por prova ≈ **3400 moedas**: dá para as 4 primeiras peças (1300) e sobra.

**Teste (Play; o `perfil.json` de teste foi apagado depois):** sem compras, a curva inclinada e a reta com rampa foram recusadas e a reta entrou; com 600 moedas, "inclinadas" comprada (sobra 200) e a inclinada entrou; o loop: "Faltam 800 moedas."; "Desbloquear tudo" deixou a rampa entrar; corrida livre de 2 carros, gente em 1º: +15. O "Desbloquear tudo" era um `Toggle` com o texto escuro sobre o fundo escuro: virou um botão "Desbloquear tudo: LIGADO/desligado".

### 74.1 Selo das moedas e o botão do painel na carreira

- **Selo** (`.coin-chip`, `RaceController.Shop.cs`): canto de cima à direita, disco dourado "$" e o total (pt-BR, "2.390"). Aparece no menu, no construtor, na carreira fora da prova e na Loja; nas telas de corrida (aba Corrida, Campeonato, Online, a prova da carreira) só com o "+N", 40 px mais abaixo (o menu da câmera fica no canto). Clicar abre a Loja (fora da prova). Ao ganhar (`Progresso.Earned`): o número sobe contando (`CoinCountRate`), o selo pulsa 0,5 s (+18%) e um "+N" verde sobe e some em 2,2 s (`CoinPopTime`). A barra de cima da carreira (`.k-top`) para 168 px antes da borda, para não ficar embaixo do selo.
- **Bug:** na carreira, a tecla Tab (ou a janela estreita) chamava `SetSide`, que mostrava "☰ Painel (Tab)" por baixo do "◀ Saves". Agora `SetSide` respeita `chromeHidden` e o Tab não faz nada com a carreira na tela.

## 75. Carreira: Clube, Regional e Nacional (fase 7)

`carreira.json` tem as 4 regiões (41 nós). Cada região nova segue a forma da Garagem: corrida → relógio → (corrida | oficina | desafio) → relógio → (dois desafios) → rival → campeonato. Abre quando o jogador é **campeão** (★★) da anterior.

| Região | Faixas | IA nas corridas | Rival | Campeonato |
|---|---|---|---|---|
| Clube | 4 | 75 → 95 | Marina Faísca (IA 105, `#E04B95`, motor curto, bolha lisa, chassi leve) na clube-c3 | Taça Clube: clube-c1, c2, c3; Rafa Turbo 90, Dona Célia 95, Marina 105 |
| Regional | 6 | 100 → 120 | Dr. Curva (IA 130, `#9333EA`, bolha asa, pneu macio) na regional-8 | Copa Regional: regional-c1, c3, c4; 5 IA de 110 a 130 |
| Nacional | 8 | 125 → 140 | O Campeão (IA 150, `#F2B705`, curto, asa, macio, pesado) na nacional-8 | Grande Prêmio Nacional: nacional-c1, c2, c4, c5; 7 IA de 125 a 150 |

- **Estrelas para o rival:** Clube 14, Regional 16, Nacional 18 (de 30).
- **Oficinas:** Clube (inclinadas e troca de faixa, 40 peças, exige a inclinada); Regional (+ curva em C e salto, 48, exige a curva em C); Nacional (+ loop, 56, exige o loop). Todas com rampas e com as peças já abertas (seção 72.1).
- **Desafios:** Noite de Chuva (molhada), Último de Pé (sobrevivência 2 + turbo livre), Largada do Fundo (atrasada 2 s); Ziguezague Molhado (molhada + pneu macio e chassi pesado), Mirante (turbo livre + sobrevivência 3), Largada Pesada (atrasada + motor longo, pneu duro, chassi pesado); Abismo (sobrevivência 2), Serra Molhada (molhada, 7 adversários), Troca Final (atrasada + turbo livre, 7 adversários).
- **Relógios** (bronze · prata · ouro, s): clube-2 5,43 · 5,06 · 4,59; clube-6 5,34 · 4,88 · 4,68; regional-2 10,36 · 9,97 · 9,32; regional-6 7,29 · 7,00 · 6,86; nacional-2 8,35 · 8,02 · 7,80; nacional-6 8,26 · 7,80 · 7,52. Com salto ou loop o piloto ótimo do `SetupCalib` não anda (não sabe saltar): o ouro é a melhor volta média do mestre 150 − 3% (regional-2 9,61; regional-6 7,07; nacional-2 8,55; nacional-6 7,75); onde a prata (mestre 125) saiu igual ou pior que o bronze (IA 90), a prata é bronze − 4%. O mestre 150 ainda cai às vezes nos saltos das pistas largas (1,9 e 2,0 por prova na regional-2 e nacional-2).
- **Campeonato por tempo** (`NodeDef.porTempo`, `segundos`): nas pistas largas, por voltas o jogador correria uma bateria por trilho (4, 6 ou 8 por etapa). Por tempo (as regras da seção 26) é **uma bateria por etapa** com todos, em manches de `segundos / trilhos`, cada um passando por todos os trilhos: Clube 90 s, Regional 120 s, Nacional 160 s. `Championship.byTime`, `Stage.secs`, `MakeHeats(…, byTime)`, sem corte; a linha da bateria e a posição usam a distância.

**Teste (Play, save 3 de teste apagado; moedas do perfil devolvidas):** verificação sem cena: as 41 provas com as pistas certas e no número de faixas da região, 3 estrelas cada, `depois` válidos; o save 1 do jogador (campeão da Garagem) abre o Clube. Salão do Clube: 4 trilhos, 3 carros, IA 75, mestre 150 no lugar do jogador em 1º, ★★★. Taça Clube: por tempo, 3 baterias para 3 etapas, 90 s; o mestre 150 venceu as 3: 33 pts (Marina 24, Rafa 17, Dona Célia 16), ★★★, Regional aberto. Mapa do Clube com 10 pinos.

## 76. Pista molhada: efeitos (VFX)

Só visual (`Race/RaceController.Wet.cs`); a aderência menor continua vindo da regra `molhada` (`Career.Wet = 0,8`). Liga sozinho nas provas da carreira com a regra `molhada` (telas Race e Result: `WantWet`) e desliga ao sair.

- **Chuva:** `ParticleSystem` com riscos esticados (`Stretch`, `velocityScale 0,035`), 900/s, tamanho 0,012–0,022, azul-claro com alfa 0,35, numa caixa de 26 × 26 (× √`Scale` na pista larga) centrada no ponto da mesa que a câmera olha (o raio da câmera até y = 0), nascendo a 4 × √`Scale` (no máximo 60% da altura da câmera) e durando o tempo de chegar na mesa (`h / 14`). Antes ela nascia acima da câmera e os riscos passavam colados na lente, enormes.
- **Pista:** `MaterialPropertyBlock` em cada `MeshRenderer` filho do construtor (os materiais do projeto não mudam): `_BaseColor × 0,7` e `_Smoothness` 0,82. Reaplicado a cada 0,5 s se o número de peças mudou (a pista se reconstrói ao trocar de prova); `SetPropertyBlock(null)` ao desligar.
- **Luz:** a principal (`RenderSettings.sun`) × 0,7, devolvida ao desligar.
- **Spray:** névoa nas duas rodas de trás (`RearWheels`) de cada carro no trilho acima de 1,5 células/s, até 70 por segundo pela fração da velocidade máxima; para trás e para cima × v, gravidade 0,25, 0,35–0,6 s, cresce 0,6 → 1,6 e some. Textura gerada (`SoftDot`, bolinha 32 × 32 com borda suave): sem ela o `Sprites/Default` desenha quadradinhos.
- **Teste:** Chuva na Garagem com a IA no lugar do jogador: chuva com ~700 partículas, spray ~66, carros andando; captura conferida.

### 75.1 Playtest das regiões (mestre 150 no lugar do jogador)

`Editor/CareerPlaytest.cs`: `CareerPlaytest.Run(região, qualidade)` no Play corre cada prova da região (menos a oficina) com a IA no lugar do jogador, num save de teste (slot 3, apagado no fim; moedas do perfil devolvidas; `AssetDatabase.Refresh` antes, senão o `Resources` devolve o `carreira.json` antigo). Mostra estrelas, posição (ou placar, ou volta), saídas suas e da IA. O que ele achou e o que mudou:

- **Trilhos de comprimentos diferentes.** Sem troca de faixa, o trilho de fora chega a ser 14% mais longo (clube-1: 38,1 / 36,5 / 34,9 / 33,4; regional-1: 54,3 → 49,1; nacional-1: 67,4 → 62,0). O jogador corria sempre no trilho 1 — o mais longo nessas pistas. Agora (`FairLanes`, corridas, desafios e oficina; não no relógio, medido no trilho 1, nem no rival, que troca) os carros ocupam um bloco de trilhos vizinhos no meio e o jogador fica no **mais curto** do bloco. No mediano não bastava: nas pistas de loop e salto a IA de 115 anda igual à de 150 (melhor volta 10,7–11,0 s na nacional-1) e a chegada seguia o comprimento dos trilhos.
- **Mestre no salto:** chegando na rampa acima da velocidade pedida, o mestre ainda punha 1% e freava demais (o mesmo defeito da seção 70); agora só a fração. regional-1: IA 100 23,6 s, 125 23,4, 150 23,3, sem saídas (antes o 150 era mais lento que o 100). Nas pistas de salto as qualidades ficam próximas: todas miram a mesma velocidade de decolagem.
- **Colisão no loop:** a checagem de altura usava o nível da pista (`CarZ`), que não muda no loop; o carro subindo no loop "batia" no vizinho que deslizava ao lado (`LoopShift`). Agora vale a altura real: diferença > 0,18 (o carrinho) e não há toque (já era assim para quem está no ar). 8 carros, 3 corridas: nacional-1 de 8 saídas e 18 toques para 0 e 0; nacional-c2, c5 e 8: 0–1 saída. A curva inclinada dá 0,13 entre trilhos vizinhos: não muda.
- **Ajustes:** Largada Pesada (IA 105, atraso 1,5 s, só pneu duro e chassi pesado); Dr. Curva IA 118; Nacional começa em 115 (Estádio 115, Looping 120, oficina 120, Abismo 125, Serra 115 com 5 adversários e ★ até o 4º, Troca Final 130 só com largada atrasada e 5 adversários, O Campeão 142); pilotos do Grande Prêmio −8 (O Campeão 142).
- **Resultado final (mestre 150):** Clube ★★★ em tudo menos os relógios (★★ e ★), Marina 2×0, Taça campeão 3/3. Regional ★★★ nas corridas e desafios, Dr. Curva 0×2, Copa 2º. Nacional: Estádio 2º, Looping e Abismo 1º, Troca Final 3º, O Campeão 0×2, Grande Prêmio campeão. Os dois rivais finais (com carro melhor que o padrão) ainda vencem o mestre; o jogador bom é mais rápido que o mestre nas curvas — falta jogar.

## 77. Tipo de turbo no ajuste do carro

Quinta peça do `CarSetup` (seção 47): o tipo de turbo, no campo `nitro`, com 0 padrão, 1 explosivo e 2 eficiente. Explosivo: mais explosão, menos volume. Eficiente: menos explosão, mais volume. Os nomes da tela estão em `CarSetup.NitroNames`; os ids e o JSON usam `nitro`. Muda só o turbo (seção 37): quanto ele soma à velocidade máxima e quanto dura o tanque cheio. O tanque enche igual nos três.

| Turbo | Velocidade a mais | Tanque cheio dura | boost × tempo |
|---|---|---|---|
| Padrão | +25% (`RaceSim.TurboBoost`) | 3 s (`RaceSim.TurboTime`) | 0,75 |
| Explosivo | +35% (`CarSetup.NitroForteBoost`) | 2,2 s (`NitroForteTime`) | 0,77 |
| Eficiente | +17% (`NitroLongoBoost`) | 4,5 s (`NitroLongoTime`) | 0,765 |

```csharp
public float Boost => nitro == 1 ? NitroForteBoost : nitro == 2 ? NitroLongoBoost : RaceSim.TurboBoost;
public float BurnTime => nitro == 1 ? NitroForteTime : nitro == 2 ? NitroLongoTime : RaceSim.TurboTime;
// RaceSim.Step
float top = set.vmax * Speed * su.Top * (tb ? 1f + su.Boost : 1f);
if (tb) { c.turbo = Mathf.Max(0f, c.turbo - dt / su.BurnTime); c.turboLap = true; }
// IA: só usa onde nem a velocidade com o nitro dela pede freio
c.boost = set.turbo && c.turbo > 0f && need > set.vmax * Speed * setup[k].Top * (1f + setup[k].Boost);
```

- **Por que boost × tempo.** O motor busca a velocidade-alvo em exponencial (`Accel · (T·top − v)`), que é linear: numa reta sem fim, o tanque inteiro rende `v · boost · tempo` de distância, somando a subida e a volta ao normal. Com os três perto de 0,75, nenhum é melhor sempre. O explosivo rende nas retas compridas e para ultrapassar; o eficiente, nas pistas de reta curta, onde +35% não cabe antes da curva.
- **Cartão "Carro":** linha Turbo (Explosivo · Padrão · Eficiente) e o texto "+35% de velocidade máxima por 2,2 s de tanque cheio (mais explosão, menos volume)". `Resumo` mostra "turbo explosivo"; `Padrao` e `Clamped` contam o nitro.
- **Online e campeonato:** o código do ajuste (`CarCode`, seção 48) soma `162 × nitro`. Com o nitro padrão, o código é o mesmo de antes (1–162). `Same` compara o nitro. O JSON (`Pilot.carro`, `PilotSlot.carro`) ganha `nitro`, que é 0 nos arquivos antigos.
- **Sem mudança:** o nitro padrão usa as constantes de antes, então a física fica bit a bit igual. A IA continua no padrão (`AiCar`), e a `SetupCalib` segue nas 81 combinações sem nitro.
- **Teste** (`script eval`; IA 100 sozinha, 2 voltas, tanque cheio na largada; tempo de prova):

  | Pista | Padrão | Explosivo | Eficiente |
  |---|---|---|---|
  | garagem-1 | 6,85 | 6,77 | 6,77 |
  | clube-3 | 11,97 | 11,82 | 12,05 |
  | regional-1 | 16,27 (1 saída) | 14,97 | 15,45 |
  | regional-4 | 18,97 | 18,95 | 19,00 |
  | nacional-1 | 22,65 | 22,63 | 22,65 |
  | nacional-7 | 23,70 | 23,43 | 23,47 |

  As diferenças ficam abaixo de 1,5%, menos onde o padrão saiu da pista. A IA guarda tanque com o eficiente (sobra 0,36 a 0,73 em pista curva), porque só aciona onde a curva à frente aguenta.

## 78. Garagem do carro: moedas da carreira compram upgrades (fase U)

A moeda deixou de comprar peça de pista. Agora ela é do save da carreira (cada slot tem as suas) e compra o carro da carreira. Fora da carreira (corrida livre, campeonato, online) o ajuste continua todo livre, sem preparação, e nada paga moeda.

### Peças de pista: abertas pela carreira

`Progresso.Pecas` (`Profile/PlayerProfile.cs`) diz que prova abre cada grupo: a primeira em que a peça aparece. Terminar essa prova com pelo menos ★, em qualquer save, abre a peça no construtor e no Q.

| Grupo | Prova que abre |
|---|---|
| Reta curtinha | `garagem-oficina` |
| Curvas inclinadas | `clube-1` |
| Troca de faixa | `clube-2` |
| Subida e descida | `clube-3` |
| Salto vão 1 | `regional-1` |
| Curva em C | `regional-3` |
| Loop | `nacional-1` |
| Saltos de vão 2 e 3 | `nacional-2` |

- `Progresso.Owns` lê os 3 saves uma vez e guarda o resultado. `Career.Save` chama `Progresso.Refresh()`, que limpa o resultado e avisa (`Changed`), e as travas se refazem.
- O botão Loja do menu inicial virou **Peças**: a lista com "✓ aberta" ou "Abre em Clube › Troca de Faixa", mais o "Desbloquear tudo" de teste.
- Cadeado e aviso: "Troca de faixa: abre na carreira (Clube › Troca de Faixa)". O resultado da prova mostra "Abriu: peça nova no construtor: …".
- `PlayerProfile` ficou só com `tudo`; os campos antigos do `perfil.json` (`moedas`, `compras`…) são ignorados.

### Moedas no save

Campos novos do `CareerSave`: `moedas`, `garagem`, `ultimoNo`, `seguidas` e `versao`.

Prêmios (em `Career`, `CareerData.cs`):
- estrela nova: 50 / 75 / 100;
- rival vencido: 300;
- campeão da região: 500 / 800 / 1200 / 2000;
- a corrida em si: 10 + 5 por carro que ficou atrás, e metade a partir da 4ª vez seguida na mesma prova.

O recorde de volta e as corridas fora da carreira não pagam mais.

**Save antigo** (`versao` 0): ao carregar, recebe de uma vez o que as estrelas, rivais e títulos dele valem (`Career.Upgrade`). O slot 1 do teste, com 20 nós, ficou com 5.600 moedas.

### O que se compra (`Career/CarShop.cs`)

Cada opção de cada peça (5 peças × 3 opções = 15 trilhas) tem a **sua própria trilha de 10 níveis**. O motor curto e o motor longo evoluem separados. Trocar de opção não perde nada: cada uma guarda os seus níveis, só que eles não vão junto para a outra.

```csharp
[Serializable] public class CarGarage { public CarSetup carro; public List<string> opcoes; public int[] niveis /* 15: peça × 3 + opção */; }
```

- **Abrir a opção** fora do padrão (o padrão já vem aberto):

  | Opção | Preço | Abre na região |
  |---|---|---|
  | Pneu macio · duro | 150 cada | Garagem |
  | Motor curto · longo | 200 cada | Garagem |
  | Bolha asa · lisa | 250 cada | Clube |
  | Chassi leve · pesado | 250 cada | Clube |
  | Turbo explosivo · eficiente | 400 cada | Regional |

- **Níveis:** o nível n custa 50 × n, então a trilha inteira custa 2.750. O nível máximo à venda depende da região mais adiantada aberta no save (`CarShop.LevelCap`):

  | Região | Nível máximo |
  |---|---|
  | Garagem | 3 |
  | Clube | 6 |
  | Regional | 8 |
  | Nacional | 10 |

- **Economia:** uma carreira com ★★★ rende cerca de 14.000 moedas, o bastante para levar umas 5 trilhas ao 10 (uma por peça). Ninguém compra tudo: é preciso escolher onde investir.

**O que cada nível dá.** Cada nível reforça o ponto forte da opção; o padrão leva metade de cada lado. São campos `[NonSerialized]` no `CarSetup` (`lvMotor`, `lvBolha`, `lvPneu`, `lvChassi`, `lvNitro`, o nível da opção escolhida), fora do JSON e do código online. Em 0, todo multiplicador dá exatamente 1, então a física fica bit a bit igual.

| Peça | Opção | Por nível |
|---|---|---|
| Motor | Curto | +1% de aceleração (`LvAccel 0.01`) |
| | Longo | +0,4% de final (`LvTop 0.004`) |
| Pneu | Macio | +0,25% de aderência (`LvGrip 0.0025`) |
| | Duro | +0,4% de final |
| Bolha | Asa | +0,3 ponto de aerodinâmica (`LvAero 0.003`) |
| | Lisa | +0,4% de final |
| Chassi | Leve | +1,2% de resposta no gatilho e no freio (`LvResp 0.012`) |
| | Pesado | −1,5% na derrapagem, que demora mais a encher (`LvSlip 0.015`) |
| Turbo | Explosivo | +1 ponto de velocidade do turbo (`LvBoost 0.01`) |
| | Eficiente | +3% de tanque (`LvTank 0.03`) |

```csharp
static float Lv(int lv, int opt, int want) => opt == want ? lv : opt == 0 ? lv * 0.5f : 0f;
Top   = (...) * (1f + LvTop * (Lv(lvMotor, motor, 2) + Lv(lvPneu, pneu, 2) + Lv(lvBolha, bolha, 2)));
Accel = (...) * (1f + LvAccel * Lv(lvMotor, motor, 1));
Grip  = (...) * (1f + LvGrip * Lv(lvPneu, pneu, 1));
Aero  = BodyAero * Sign(bolha, 1) + LvAero * Lv(lvBolha, bolha, 1);
Resp  = (...) * (1f + LvResp * Lv(lvChassi, chassi, 1));
Slip  = (...) * (1f - LvSlip * Lv(lvChassi, chassi, 2));
Boost = (...) + LvBoost * Lv(lvNitro, nitro, 1);
BurnTime = (...) * (1f + LvTank * Lv(lvNitro, nitro, 2));
```

**Carro na prova.** `CarShop.RaceCar(save, nó)` monta o carro assim:
- usa o ajuste da garagem; uma opção que não foi comprada volta ao padrão;
- na prova com a regra "carro", usa o carro imposto;
- põe os níveis que a garagem tem para as opções que o carro usa (`CarShop.Levels`).

Vale na corrida, no desafio, no rival, na oficina e nas baterias do campeonato da região (`RunChampHeat`, piloto 0).

**Saves de antes.**
- `versao` 0: recebe de uma vez as moedas das estrelas, rivais e títulos (`Career.Upgrade`).
- `versao` 1: tinha a preparação de 3 níveis (300 / 600 / 1000 por sistema), que recebe as moedas de volta. O slot 1 tinha comprado motor 3, pneu 3, bolha 2 e turbo 2, e voltou para 5.600 moedas.
- Saves novos começam na `versao` 2.

### Tela

- **Garagem do carro**: botão no topo do mapa, tecla **G** ou clique no selo das moedas.
  - **Por peça:** as três opções. A opção comprada seleciona e mostra o nível ("Curto · 4"); a que não foi comprada mostra o preço.
  - **Embaixo de cada peça:** a trilha da opção escolhida, com ●●●○○○○○○○ 3/10, o que cada nível dá e "Nível 4 · ◎ 200", ou o motivo quando não dá para comprar.
  - **No fim:** as barras do cartão "Carro" (`DrawCarCard(..., rows: false)`).
  - Esc ou G fecha.
- O cartão da prova mostra "Seu carro: macio · níveis: macio 4 · padrão 2" ou "Carro imposto: …".
- O selo das moedas só aparece na carreira, fora da tela de saves. A tela de saves mostra as moedas de cada slot.

### Teste

- **Compra** (`script eval`):
  - Com a Garagem aberta, o nível máximo à venda é 3.
  - Níveis 1, 2 e 3 do motor padrão custam 50, 100 e 150. O 4º recusa com "Nível 4 abre na região Clube".
  - Nível de opção não aberta recusa com "Abra a opção primeiro".
  - O carro curto vai para a prova com `lvMotor` 1.
- **Cada opção no nível 10 contra a mesma opção no 0** (IA 150, média de 3 sementes; 6 pistas: garagem-1, clube-3, regional-1, regional-6, nacional-1, nacional-3). Ganho médio na prova:

  | Peça | Opções | Ganho |
  |---|---|---|
  | Motor | padrão · curto · longo | 0,4 · 0,3 · 0,9% |
  | Pneu | médio · macio · duro | 1,0 · 1,0 · 0,1% |
  | Bolha | padrão · asa · lisa | 1,0 · 0,65 · 0,4% |
  | Chassi | padrão · leve · pesado | 1,2 · 0,8 · 0,6% |

  A medida é ruidosa: em pista curta (garagem-1, clube-3), mais velocidade final às vezes atrapalha a IA, com até −3%, mas não a física. Na primeira rodada (final 0,2%, aceleração 0,4%, aderência 0,3%, derrapagem 1%), o motor quase não rendia e o pneu macio rendia demais; daí os valores atuais. O piloto ótimo do `SetupCalib` não serve aqui: dá 0 nas pistas com salto e loop.
- **Região inteira** (`CareerPlaytest.Run(região, 150, nível)`, carro padrão com todas as trilhas no nível):
  - Regional, nível 8: ★★★ em tudo, menos Largada Pesada (★★). Dr. Curva 2×0, Copa campeão com 3/3.
  - Nacional, nível 10: ★★★ nas corridas e nos dois relógios. O Campeão 2×0 e GP campeão com 4/4.
  - A Serra Molhada continua com 0★ (o mestre sai da pista no molhado; isso já acontecia antes).
- **Tela:** a garagem nova foi vista no Play.

## 79. Turbo ganho por volta completa (handicap)

O tanque do turbo (seção 37) deixou de encher nas saídas de pista. Agora enche **a cada volta completa** (`RaceSim.CountLap`), com o mesmo `TurboGain(k)`: metade pela posição, metade pela distância até o líder. Assim, quem está atrás ganha mais (handicap) e sair da pista não dá mais prêmio.

```csharp
public const float TurboGainMin = 0.1f, TurboGainMax = 0.4f, TurboBoost = 0.25f, TurboTime = 3f;   // eram 0.2 e 0.5 por saída
// CountLap, ao contar a volta (mesmo a volta com troca de trilho):
if (set.turbo) c.turbo = Mathf.Min(1f, c.turbo + TurboGain(k));
```

- **Valores.** As saídas eram raras e as voltas são frequentes, por isso o ganho caiu: o líder recebe 0,1 de tanque por volta e o último, longe, 0,4.
- **Som.** O "power-up" do tanque (`turboFillClip`) toca quando o tanque sobe, então passou a tocar no fim da volta.
- **Ajuda.** O texto de ajuda da corrida foi atualizado.
- **Online.** A lógica fica no `RaceSim` do host; os dois lados precisam da mesma versão.
- **Teste** (`script eval`; IA 100, 90, 80… juntas, 8 voltas, com batida; tempo do 1º ao último):

  | Pista | Sem turbo | Com turbo por volta | Tanque ganho na prova |
  |---|---|---|---|
  | clube-1 (4 carros) | 36,3 → 39,1 s (2,8 s) | 35,7 → 37,7 s (2,0 s) | IA 100: 1,0 · IA 70: 2,6 |
  | regional-1 (6 carros) | 61,9 → 67,6 s (5,7 s) | 62,5 → 66,6 s (4,1 s) | IA 100: 0,8 · IA 50: 2,5 |

  O pelotão fica mais junto e todos ainda fazem pelo menos uma volta limpa (sem turbo), que vale para melhor volta e recorde.

## 80. Modelos de bolha

Cada bolha (seção 46) ganhou **3 modelos**. O modelo é **só visual**: a física, a caixa de colisão (0,60 × 0,32) e o JSON da pista não mudam. O desenho segue o que a bolha faz:
- **Padrão** é equilibrado: carros de rua e de rali.
- **Asa** é pressão aerodinâmica: asas grandes, lâminas e aletas.
- **Lisa** é pouco arrasto: carros fechados, de bico fino e barbatana.

| Bolha | 0 (de sempre) | 1 | 2 |
|---|---|---|---|
| Padrão | Clássico | **Coupé GT**: fastback de turismo, faixas duplas no capô, faróis e rabeta levantada | **Rali**: hatch alto e quadrado, tomada e barra de faróis no teto, número na porta e para-lamas |
| Asa | Fórmula | **Protótipo**: endurance fechado, bolha de cabine, barbatana, asa larga com aletas, entradas de ar | **Asa dupla**: casco fino, rodas de fora, asa enorme sobre a cabine em 4 apoios, duas lâminas na frente |
| Lisa | Gota | **Flecha**: cunha baixa de bico fino, saia, duas barbatanas pequenas e difusor | **Bala**: charuto de recorde, bico redondo, bolha da cabine lá na frente, barbatana alta e faixas |

### Abrir pela carreira, usar em todo lugar

`Progresso.Modelos` (`Profile/PlayerProfile.cs`). O modelo 0 vem aberto. Os outros abrem quando um nó da carreira, em qualquer save, chega às estrelas pedidas. Depois de aberto, o modelo vale em **todos os modos**: corrida livre, campeonato, online e carreira.

| Modelo | Abre ao |
|---|---|
| Coupé GT | vencer Tio Beto (`garagem-9`) |
| Rali | ser campeão da Copa Garagem (`garagem-copa`, ★★) |
| Flecha | vencer Marina Faísca (`clube-marina`) |
| Protótipo | vencer Dr. Curva (`regional-drcurva`) |
| Bala | ser campeão da Copa Regional (`regional-copa`, ★★) |
| Asa dupla | vencer O Campeão (`nacional-campeao`) |

- **Rivais:** cada rival corre com o modelo que entrega: Tio Beto de Coupé GT, Marina de Flecha, Dr. Curva de Protótipo e O Campeão de Asa dupla. Isso vale no `rivalCarro` e nos pilotos dos campeonatos (`"modelo"` no `carreira.json`). Você vê o carro dele antes de ganhá-lo.
- **Resultado da prova:** "Modelo novo: Coupé GT (bolha padrão). Vale em todos os modos (cartão Carro)."
- O `Progresso.Scan` lê os saves junto com as peças (seção 78) e guarda o resultado; `Career.Save` → `Refresh`.

### Dados e rede

- `CarSetup.modelo` (0–2) vai para o JSON (`PilotSlot.carro`, `Pilot.carro`, nós da carreira); arquivos antigos leem 0. `Clamped` e `Same` contam o modelo; `Padrao` e `Resumo` não, porque são da física.
- **Código online** (seção 48): soma `486 × modelo`, de 1 a 1.458. Com o modelo 0 e o turbo padrão, o código é o mesmo de antes. Teste: os 1.458 códigos vão e voltam sem erro.
- `CarView.SetBody(body, modelo)` refaz o carrinho. O cache das malhas usa `Bolha/Modelo/peça`. O modelo importado (`TrackTheme.carModels`) só substitui o modelo 0. O fantasma usa o modelo dele.

### Tela

- **Cartão "Carro"** (corrida livre, campeonato, escolha antes da etapa): linha **Modelo** embaixo da Bolha, com os 3 modelos da bolha escolhida. Os fechados aparecem com 🔒 e a dica "Vença Dr. Curva (Regional) na carreira.". Trocar a bolha volta para o modelo 0 se o mesmo número estiver fechado na bolha nova.
- **Garagem do carro** (carreira): a mesma linha embaixo da bolha. Num carro imposto pela regra "carro", o seu modelo vai junto se ele estiver aberto para a bolha imposta.

### Teste

- **No Play:** os 9 modelos lado a lado, em duas câmeras, nas três cores (vermelho, azul e amarelo; amarelo usa o detalhe escuro).
- **Abertura** (`script eval`, com o "Desbloquear tudo" desligado só na memória): o slot 1, que venceu Tio Beto, Marina e a Copa Garagem, abre Coupé GT, Rali e Flecha. Protótipo, Bala e Asa dupla aparecem fechados, com a dica certa.
- **JSON:** `{"bolha":1,"modelo":2,…}`.


## 81. Turbo também na saída de pista

O tanque do turbo enche **a cada volta completa** (seção 79) e ganha **um pouco a cada saída de pista** (`RaceSim.Deslot`): `TurboOff` (¼) do `TurboGain(k)` da volta, que olha a posição e a distância até o líder, meio a meio. O líder ganha 0,025 por saída; o último colado no líder, 0,0625; o último longe (≥ meia volta), 0,1. Vale para qualquer saída (curva, derrapagem, batida, loop, salto), só com a prova valendo (`Phase.Running`) e fora do teste de pista.

```csharp
public const float TurboOff = 0.25f;
// Deslot, depois de contar a saída:
if (set.turbo && phase == Phase.Running && !test) c.turbo = Mathf.Min(1f, c.turbo + TurboOff * TurboGain(k));
```

- **Ideia.** Quem sai perde o tempo de recolocar e ganha um pouco de turbo para se recuperar, como na seção 37, mas bem menos que uma volta. Assim, sair de propósito não compensa.
- **Som.** O "power-up" do tanque toca também na saída, porque ele toca sempre que o tanque sobe.
- **Ajuda.** O texto de ajuda da corrida foi atualizado.
- **Online.** A lógica fica no `RaceSim` do host; os dois lados precisam da mesma versão.
- **Teste:** ainda não rodado (o Editor estava fechado).

## 82. Bolha lisa com velocidade final de verdade

Feedback dos testes: o melhor carro era sempre asa · pesado · macio, e a lisa não tinha destaque. Ela dava só +0,8% de final (menos que o motor longo, 1,25%, e o pneu duro, 1,5%) e ainda perdia 3,5% de aerodinâmica, ou seja, aderência nas curvas rápidas. Subir só a final não bastava: com 3,5% de final e a aerodinâmica −3,5%, a lisa ainda perdia de 1 a 3% no Oval, no Quadrado e nas Retas longas inclinada.

### 82.1 O que mudou (`CarSetup`, em `Race/RaceSim.cs`)

- **Lisa:** final +3% (`BodySlick 0.03`) e aerodinâmica 0, igual à do padrão. É a peça da velocidade final.
- **Asa:** igual: aerodinâmica +3,5% (`BodyAero`), final −0,8% (`BodyTop`).
- `Top`: o fator da bolha é `bolha == 1 ? 1 − BodyTop : bolha == 2 ? 1 + BodySlick : 1`. `Aero`: `bolha == 1 ? BodyAero : 0` mais os níveis da carreira (iguais).
- O carro padrão não mudou: Oval, robô 100, 5 voltas, `Random.InitState(7)`: 23,73314 s, o mesmo da 52.4.
- `SetupCalib.Sens` mede agora "asa final" e "lisa final" separados (10 números).

### 82.2 Calibração

`SetupCalib.Run(0, 5)` com `BodySlick` 0,015 · 0,025 · 0,03 (e 0,02 · 0,035 com a aerodinâmica antiga). Ficou 0,03. Média das 27 combinações com a opção contra a média geral (negativo = mais rápido):

| Pista | Asa antes / agora | Lisa antes / agora | Melhor combinação agora |
|---|---|---|---|
| Oval | −1,11 / −0,68 | +1,20 / +0,34 | longo/asa/macio/pesado −6,19% |
| Retas longas | +0,46 / +0,95 | −0,47 / **−1,45** | longo/lisa/duro/leve −4,34% |
| Retas longas inclinada | −2,51 / −1,92 | +2,57 / +1,38 | padrão/asa/médio/pesado −7,81% |
| Quadrado | −1,44 / −1,02 | +1,31 / +0,46 | longo/asa/macio/pesado −4,76% |
| Oval curto | −0,06 / +0,29 | +0,02 / **−0,68** | curto/lisa/macio/leve −3,33% |

A asa ganha nas pistas de curva e a lisa nas de reta e no oval curto, e a lisa perde bem menos que antes onde não é a melhor. A bolha padrão fica no meio (+0,3 a +0,55%) em todas. Pneu, motor e chassi não mudaram; o pesado continua forte nas pistas de curva (52.3).

Robô 100 nas Retas longas (5 voltas, sozinho, longo · duro · pesado): lisa 22,317 s, asa 22,666 s, padrão 22,716 s, nenhuma saída. A IA continua com a lisa nas pistas com menos de 45% de curva (52.5).

### 82.3 Salto e loop

Pista aberta de teste: 6 retas compridas, a peça, 12 retas; gatilho em 100% e turbo ligado o tempo todo; 2 trilhos. O carro mais rápido (longo · lisa · duro · explosivo) com a lisa antiga e com a nova:

| Peça | Chega no salto | Voo (células) | Nível 10 da carreira: chega · voo |
|---|---|---|---|
| Salto vão 1 | 19,42 → 19,79 | 10,7 → 11,2 | 23,24 → 23,77 · 15,1 → 15,8 |
| Salto vão 3 | 19,33 → 19,66 | 20,9 → 21,6 | 23,13 → 23,70 · 29,7 → 31,2 |

O padrão nas mesmas condições: 17,35 e 8,7 células. O pouso segue a 42: derrapagem até 0,6, perde até 60% da velocidade, nenhuma saída em nenhum caso (também na pista de 8). No loop, mais rápido só segura mais. A diferença nova é de 2% na chegada e meia célula de voo, bem menor que a que os níveis da carreira já davam.

### 82.4 Cartão "Carro"

As barras Curva lenta e Curva rápida confundiam os jogadores. Agora cada barra é de uma peça, e passar o mouse mostra a explicação (`tooltip` da linha):

| Barra | O quê | Peça |
|---|---|---|
| Final | velocidade máxima na reta | motor longo, pneu duro, bolha lisa |
| Aceleração | quanto embala ao sair da curva | motor curto |
| Aderência (`Grip`) | segura em qualquer curva | pneu macio |
| Aerodinâmica (`1 + Aero`, meia barra = 5%) | segura mais quanto mais rápido; não ajuda devagar | bolha asa |
| Agilidade | gatilho e freio | chassi leve |
| Estabilidade | demora para escapar no limite | chassi pesado |

Na garagem da carreira, o nível da asa diz "+0,3% de aerodinâmica" (era "de aderência na velocidade máxima").

## 83. Quem criou a pista e nota da pista (placar da Steam)

**Autor.** `TrackSave.autor` (campo novo no JSON; pista antiga fica sem). Não entra na identidade (`Champ.TrackHash` continua `id:sentido:altura`), então recordes e fantasmas não mudam. O construtor guarda em `TrackBuilder.Author` (lido no `Apply`, gravado no `ToSave`, zerado no `NewTrack`; vai junto no desfazer). Ao salvar na biblioteca, se a pista ainda não tem autor, ganha o de quem está jogando (`BuilderPanel.LocalAuthor`: o nome da Steam ou o nome digitado no online, até 20 letras). Quem salva uma pista de outro mantém o autor original. Pelo online o autor vai no JSON da pista (etapas, sugestões, partida rápida, pistas guardadas na largada). Aparece em todas as listas, no fim da `TrackLine`: "… · fechada · de Ana" (com o `<` neutralizado, como no `Safe`).

**Nota.** `Online/Steam/TrackRatings.cs`. Um placar (leaderboard) da Steam por identidade de pista, `nota-<hash>`, ordem decrescente, numérico; cada jogador grava a nota dele de 1 a 5 (`ForceUpdate`: votar de novo troca a nota). A média é a das primeiras `MaxRead 2000` notas lidas (`DownloadLeaderboardEntries`, global); o total é o `GetLeaderboardEntryCount`. Ler usa `FindLeaderboard` (nunca cria o placar; sem placar = sem notas); só dar a nota cria (`FindOrCreateLeaderboard`).
- Um pedido de cada vez numa fila (`Tick`, chamado no `RaceController.Update`, que só roda os callbacks da Steam com pedido andando); cada pedido tem `Timeout 15` s; o resultado vale `Fresh 600` s. `Rate` já muda a média daqui na hora, se ela já foi lida (antes disso guarda só a nota própria, para não mostrar uma média de 1 voto), e lê de novo depois que a Steam confirma. Uma leitura que saiu antes de um voto ainda na fila é velha: ela não troca a média daqui (`Voting`). `Version` sobe a cada nota que chega: a biblioteca (`BuilderPanel.Update`) e o lobby e o resultado (`RaceController.RatingsRedraw`) se redesenham no máximo uma vez por segundo.
- **Onde dar a nota:** no resultado de **cada corrida online** (campeonato e partida rápida), embaixo da classificação, no banner (`DrawRate`, `.rate-box`): "Que nota você dá para esta pista?", 5 estrelas clicáveis (☆/★, `.rate-star`) e "média ★ 4,2 · 12 notas". Com nota já dada, as estrelas vêm preenchidas e o clique troca. Só com a Steam aberta (sem ela o cartão não aparece).
- **Onde aparece a média:** em todas as listas, no fim da `TrackLine` ("· ★ 4,2 (12)"): biblioteca, etapas e pistas disponíveis do lobby e sugestões. A nota é por identidade, então a mesma pista em 2 e em 4 trilhos tem notas separadas, como os recordes.
- **Limites:** com o AppId 480 (Spacewar) os placares são do app de teste da Valve e qualquer um com esse AppId pode mexer: vale só para testar. Com o AppId próprio, as notas passam a ser só do jogo (os placares de teste não vão junto). O voto é preso à conta da Steam. Quem joga pelo servidor Node sem a Steam não vê nem dá nota. A Oficina (Workshop) fica para depois.
- Teste (`script eval`, sem cena): autor "Ana" volta no JSON e a identidade é a mesma com e sem autor; `TrackLine` dá "6 trilhos · 33 peças · 54,6 m · fechada · de Ana"; JSON sem o campo dá autor vazio. Com a Steam aberta (AppId 480), ler a nota da Oval (`a34f4cb9`) respondeu "sem placar, 0 notas" em menos de 5 s. Não foi gravada nota de teste (criaria um placar no Spacewar), não visto no Play.

## 84. Revisão da interface (Autorama Mania Definitive Edition 1)

Primeira leva das propostas de `docs/PROPOSTAS-UI.md` (branch `melhorias-ui`). A lógica do jogo não muda; só a apresentação.

**Nome.** A tela inicial mostra **AUTORAMA MANIA · DEFINITIVE EDITION 1**. O `productName` do `ProjectSettings` continua `AutoramaMania`: ele dá o nome da pasta de `Application.persistentDataPath`, e trocá-lo esconderia pistas, recordes e carreiras de quem já joga.

**Menu inicial em tela cheia** (`BuilderPanel.BuildStartMenu`, `.start*`): o logo animado (seção 85) e, à direita, a Carreira em destaque (cartão largo) e quatro cartões: Corrida, Campeonato, Online e Construtor. Peças, Opções e Sair ficam no pé, à esquerda. Com o menu aberto, a barra lateral, as réguas, o selo de status e a barra de ações somem (`ApplyChrome`, que junta `chromeHidden` da carreira e `MenuOpen`).

**Sem abas.** A barra lateral não tem mais as abas Construtor · Corrida · Campeonato · Online: o título dela é o nome do modo (`panelTitle`) e o caminho é menu → modo → ⌂ volta ao menu. No construtor, com o circuito fechado, o selo de cima ganha **Correr nesta pista** (`RaceHereRequested`): abre a Corrida com `set.track = "builder"`.

**Consertos.** Réguas, célula e escala só no construtor (antes a régua de cima vazava na corrida, porque `cam.IsTopView` valia também ali). A barra lateral não tem rolagem horizontal. O título não quebra; o selo de status quebra a linha em vez de cortar.

**Ícones desenhados** (`View/UiIcon.cs`): `VisualElement` que desenha com o `Painter2D` numa caixa de 24 × 24, na cor do texto, traço 2. Tipos: `construir`, `carreira`, `correr`, `campeonato`, `online`, `pecas`, `opcoes`, `sair`, `inicio`, `esconder`, `painel`, `desfazer`, `refazer`, `inverter`, `girar`, `apagar`, `enquadrar`, `menos`, `mais`, `parar`, `fechar`, `camera`, `carro`, `estrela`. `BuilderPanel.IconBtn(texto, ícone, ação)` monta um botão com ícone (sem texto, só o ícone). A barra de ações da mesa e os botões ⌂ e ◀ usam isso no lugar dos glifos Unicode (o `⚑` saía como quadrado).

**Dica própria** (`BuilderPanel.BuildTip`, `.tip`): o UI Toolkit não desenha o `tooltip` no jogo. Parado 0,4 s em cima de um elemento com `tooltip` (ou dentro dele), aparece um balão perto do ponteiro; sair ou clicar esconde. Vale para os `tooltip` que já existiam.

**"?" nas seções** (`BuilderPanel.FoldHints`, `.sec-head`, `.sec-q`): os parágrafos `.hint` que já têm texto na montagem ficam escondidos atrás de um "?" no título da seção. Os `.hint` que nascem vazios são avisos que mudam com o jogo e ficam sempre à mostra. Roda no `BuilderPanel` (construtor) e no fim do `Start` do `RaceController` (todas as telas montadas até ali). Os Atalhos do construtor viraram uma sanfona fechada.

**Tipo e cor** (topo de `Construtor.uss`):
- Superfícies em quatro níveis: `--sup-0` (13, 17, 15), `--sup-1` (22, 28, 25), `--sup-2` (31, 39, 35) e `--sup-3` (42, 52, 48).
- Papéis de cor:
  - amarelo `--destaque` para ação principal, escolhido e foco;
  - `--premio` (232, 181, 74) para estrela, moeda e recorde;
  - `--roxo` (196, 120, 255) para a melhor volta.
- O botão branco `btn--primary` virou amarelo: um primário só.
- Seções são cartões (`--sup-2`, borda de 10 px) com título branco e um traço amarelo à esquerda.
- Letra: 12 px no mínimo e 14 no corpo; títulos e números grandes em negrito itálico.
- A barra lateral passou de 340 para 360 px. Os botões segmentados dividem a largura (`flex-grow`), então "8 trilhos" não corta mais.

**Controles padrão no tema** (`UI/TemaRuntime.tss`): campo de texto, caixa de seleção (amarela quando marcada), lista suspensa e a lista que abre, slider, sanfona e barra de rolagem fina sem setas. Ficam no tema, e não na `Construtor.uss`, porque a lista da `DropdownField` abre na raiz do painel, fora da folha do jogo.

**Movimento e som:**
- `transition` de 0,12 s em botões, peças da paleta, cartões, pinos e saves, com `scale` 1,03 no hover dos cartões.
- Clique curto (1,8 kHz, 50 ms, `RaceController.Audio`, `uiClick`) em qualquer botão habilitado, no volume da corrida.

**HUD:**
- Painéis dos jogadores com no máximo 440 px cada, centrados, e acelerador de 64 px (antes 84).
- Relógio da prova com 30 px; contagem e banner em itálico.
- Minimapa sem a faixa vazia: a altura acompanha a forma da pista, entre 35% e 100% da largura. `RaceMinimap.SetWidth` e `ToMap` usam a escala menor dos dois eixos.

**Preparação em tela cheia: testada e desfeita.** Corrida, Campeonato e Online chegaram a virar uma tela cheia com as seções em cartões de 2 ou 3 colunas, enquanto os carros estavam no grid. No teste, o resultado ficou pior que o painel lateral, e as três telas voltaram para o painel (com o visual novo dos cartões). Ficou a correção que nasceu ali: quando `RaceUI` muda (menu aberto e fechado), `DrawPadHeads` redesenha os painéis dos jogadores.

**Torre de posições** (proposta F, `UpdateHud`, `.hud`):
- As fichas saíram do topo e formam uma coluna de 230 px no canto de cima, à esquerda da mesa (`top` 52, abaixo do botão do painel).
- Cada ficha é absoluta, na altura da posição (`HudRow`: altura da ficha + 4). A transição de `top` (0,3 s) anima as ultrapassagens.
- A bolinha da cor virou um traço vertical.
- A narração fica embaixo do relógio.
- O minimapa volta uma vez para o canto de cima, à direita (`RaceSettings.miniV`), para não cair em cima da torre.

**Diferenças na torre** (`UpdateHud`, `.hud-cur`): a torre tem 270 px.
- À direita de cada ficha, a diferença para o carro da frente, em segundos, com uma casa ("+0,4"). O líder mostra "LÍDER" em amarelo.
- O tempo vem do histórico das etiquetas do F1 (`TagGap`): quanto tempo faz que o da frente passou por onde este está agora.
- Uma volta ou mais atrás (`Dist` do da frente − `Dist` dele ≥ 1): "+1 v", "+2 v"…
- Sem histórico (o começo de cada manche, na corrida por tempo, porque o histórico recomeça com o relógio): a distância vezes a melhor volta (ou a última) do da frente.
- No grid e depois da chegada, nada.
- Embaixo do nome, a melhor volta de cada um aparece sempre, também com 6 e 8 carros (antes sumia).
- Quem tem a melhor volta da prova ganha a borda roxa (`.hud-card--fast`) e "★" no tempo. Se também for o líder, a borda fica amarela com o lado direito roxo.

**Filtro das listas de pistas** (`Builder/TrackFilter.cs`, `.track-filter`): um segmentado **Todas · Minhas · Baixadas**, com a contagem de cada um, em cima de cinco listas:
- Minhas pistas, no construtor;
- Pista, na aba Corrida;
- Pistas disponíveis, no Campeonato;
- Pistas disponíveis (host) e Sugerir uma pista ao host, no Online.

Escolhemos o filtro, e não duas rolagens, porque o painel é estreito e duas caixas dividiriam a altura. Cada lista guarda o próprio filtro; trocar redesenha só ela.
- **Quando a pista é baixada** (`TrackFilter.Downloaded`):
  - `TrackSave.baixada` é verdadeiro. É um campo novo no JSON, fora da identidade, posto em `SaveRunTrack` (pistas do campeonato online e da partida rápida) e em `SaveSuggestion` (sugestão aceita pelo host);
  - ou o `autor` não é vazio e é diferente de quem joga aqui (`BuilderPanel.LocalAuthor`).
- O exemplo oval e a pista do construtor contam como minhas.
- As pistas baixadas antes deste campo, sem autor, ficam em Minhas.
- Lista vazia no filtro: "Nenhuma pista baixada. As pistas das corridas online aparecem aqui." ou "Nenhuma pista sua ainda.".
- Textos traduzidos nas cinco tabelas.
- **Teste** (`script eval`):
  - `baixada = true` dá baixada;
  - autor "Outro" dá baixada;
  - autor igual ao do jogador dá minha;
  - sem nada dá minha.
  - Na biblioteca de teste (16 pistas, autor vazio ou "Zulks"), a Corrida mostrou Todas (18), Minhas (18), Baixadas (0).

**Paleta embaixo da mesa** (proposta E, `.pal-bar`):
- Os grupos (Retas, Curvas, Curvas inclinadas, Cruzamentos e rampas, Loop e salto) viraram abas. A barra mostra as peças do grupo aberto em quadrados de 88 px, com a tecla no canto.
- As teclas valem para todas as peças, com qualquer aba aberta.
- Frente/Trás e a dica continuam no painel.
- A barra de ações foi para o canto de cima, à direita. O selo de status foi para a esquerda, embaixo da régua, e a escala fica em cima da paleta.
- "Correr nesta pista" não aparece no construtor da carreira (`TrackBuilder.AllowedEntry`).

**Menu por cima da corrida:**
- `RaceUI` é falso com o menu aberto: minimapa, placar, painéis e etiquetas somem.
- O topo, a contagem e a torre ficam invisíveis (`visible`, sem mexer no `display` deles).

**Regras da corrida em Opções.** A sanfona AJUSTES AVANÇADOS saiu da aba Corrida e foi para a tela de Opções do menu inicial (`BuildKeysUI`). Os controles continuam sendo montados na aba Corrida (para o `Labels()` de lá), mas em duas caixas soltas que a tela de Opções adota: `optRules` e `optPersonal`.
- **REGRAS DA CORRIDA:** velocidade máxima, tempo até 100%, aderência, tempo para recolocar, colisão, turbo e o limite das curvas. Embaixo do título, um aviso de onde elas valem:
  - na hora, na corrida livre e na carreira (com a pista molhada quando a prova pede);
  - copiadas na criação do campeonato offline;
  - as do host no campeonato online, enviadas na largada e fixas até o fim;
  - nunca na partida rápida, que usa as próprias (`MM_RULES`: 17, 0,5 s, 43, colisão e turbo ligados, 0,3 s).
- **SEU CONTROLE E SOM:** meia aceleração, volume e som do motor. Valem só para o jogador, em qualquer modo.
- Ao abrir Opções, `refreshAdjLabels` refaz o limite das curvas para a pista atual.
- Os textos do Campeonato e do Online que diziam "aba Corrida" agora apontam para Opções.

**Etiquetas do F1** (`RaceController.Tags`): a camada fica no índice 0 da raiz, embaixo de toda a interface (antes passava por cima do ajuste do carro).

## 85. Logo e ícone do jogo

**Nome do jogo:** **Autorama Mania - Slot Car Racing · Definitive Edition**. Ele aparece só no logo e no ícone; o `productName` continua `AutoramaMania` (seção 84).

**Arquivos** (`Assets/Autorama/Texturas/`), gerados das imagens feitas fora do jogo (o script ficou fora do projeto; os passos estão aqui):
- `logo.png` (1766 × 785; a imagem de 1774 × 887 já veio com fundo transparente): "AUTORAMA MANIA · SLOT CAR RACING · DEFINITIVE EDITION". Cortado no retângulo com alfa > 20, com 8 px de folga. Substitui no menu inicial os textos AUTORAMA, MANIA, a edição e a faixa quadriculada (as classes `.start-title--2`, `.start-edition` e `.start-flag` saíram; `.start-title` fica para a Carreira).
- **Import:** `logo.png` e `logo-brilho.png` usam *Non-Power of 2* = None e não têm mipmap. No padrão, a Unity arredondava o logo para uma potência de 2, e o `scale-to-fit` achatava o desenho. O menu **Autorama > Atualizar materiais e ícones** (`ConfigureTextures`) pula `logo*` e `icone-jogo`: antes ele reimportava tudo com mipmap e filtro de ícone e desfazia essa importação.
- `logo-brilho.png` (1766 × 785): a máscara do brilho. É branca, com alfa = alfa do logo × min(1; 1,4 · luminância)^0,7 (mais forte nas letras claras).
- `icone-jogo.png` (1254 × 1254): o ícone padrão do Player Settings (`PlayerSettings.SetIcons`, alvo `Unknown`). O preto ligado à borda (canal máximo < 30, preenchido a partir das bordas, 68 946 px) virou transparente, com 1,2 px de desfoque; sobram os cantos arredondados da moldura amarela.
- Versão anterior (2000 × 667, sem "SLOT CAR RACING"): no histórico do git, antes da troca.

**Animação** (`Builder/StartLogo.cs`, um `VisualElement`; `.start-logo` com o `logo.png` de fundo e `scale-to-fit`):
- **Entrada** (0,75 s): a escala vai de 0,35 a 1 com o *back out* (c = 1,9), gira de −7° a 0°, cai 60 px de cima e acende em 0,3 s.
- **Parado**: flutua ±4 px num período de 3,4 s, a escala respira ±1,2% e gira ±0,5°.
- **Brilho**: aos 0,55 s e depois a cada 4,5 s, uma faixa inclinada (meia largura 0,13 da largura do logo, inclinação 0,25) passa em 0,9 s, com até 75% de opacidade. O desenho é uma malha de 48 × 6 quadrados com a textura do brilho (`generateVisualContent`), e a transparência de cada vértice segue a faixa. Por isso o brilho só aparece em cima do logo. A textura vem do filho `.start-logo-brilho`, que tem tinta transparente e serve só para o USS carregar o arquivo.
- A altura segue a largura (785/1766, no `GeometryChangedEvent`). O relógio é o `Time.unscaledTime` (16 ms). `ShowMenu(true)` chama `Play()` (a entrada repete toda vez que o menu abre) e `ShowMenu(false)` chama `Stop()`.

**Menu com o logo em cima.** A primeira versão (logo à esquerda, com 42% do cartão, e os modos à direita) foi testada e não ficou boa. O logo ficou pequeno (uns 430 px numa tela de 1940), centrado na coluna enquanto o slogan e os botões do pé ficavam à esquerda, e o slogan cinza fino não combinava com o logo 3D. Como ficou:
- `.start-card` em coluna, com até 1280 px e 90% da tela. O logo fica no alto e no centro (`.start-hero`, 64% e no máximo 820 px; o logo chega a uns 364 px de altura).
- Atrás do logo, `.start-halo` (`Texturas/logo-halo.png`, 512 × 256): um halo escuro radial (alfa máximo 0,85, suavizado), esticado de −22% a −22% dos lados, −40% em cima e −30% embaixo, para a grade da mesa não brigar com o logo.
- Sem slogan: o logo já diz tudo. Primeiro o slogan virou "MONTE · CORRA · VENÇA" em maiúsculas espaçadas, mas não agradou e saiu. O `.start-sub` continua só na tela de saves da Carreira.
- Os cinco modos ficam numa faixa só (`.start-grid` em linha): cartões de 128 px, com o ícone em cima, o título e a explicação. A Carreira cresce 1,45 vez e é amarela. Peças, Opções e Sair ficam centrados no pé.

**Teste:** compila; no Play, o logo mede 496 × 191 no menu, e o logo e o brilho acham as texturas. Com o logo novo (proporção 0,444 em vez de 0,333), o logo chega a uns 364 px de altura no `.start-hero` de 820 px. Conferido no Editor: `logo` e `logo-brilho` importam em 1766 × 785, sem mipmap e com NPOT = None; o ícone do Player Settings continua o `icone-jogo`.

## 86. Aceleração e agilidade que fazem diferença

Feedback dos testes: "Aceleração e Agilidade são status que você não perde nada por sacrificar; mesmo com tudo no mínimo, o carro chega na velocidade máxima muito rápido". Confere: com `ACCEL 3.5` o carro vai do zero a 95% da final em 1,12 s (8,7 células, duas retas compridas), e do melhor ajuste (curto · leve, 1,05 s) para o pior (longo · pesado, 1,20 s) eram 0,15 s. Na calibração o motor mexia 0,07 a 0,47% na volta. O `ACCEL` não mudou (mudaria todos os carros e os recordes); mudaram as peças.

### 86.1 Valores (`CarSetup`)

| Constante | Antes | Agora |
|---|---|---|
| `MotorAccel` | 0,025 | **0,08** |
| `MotorTop` | 0,0125 | **0,045** |
| `ChassiResp` | 0,12 | **0,2** |

Derrapagem do chassi (`ChassiSlip 0.1`, `ChassiDecay 0.4`) e os níveis da carreira (`LvAccel`, `LvResp`, `LvTop`) iguais. Carro padrão igual: Oval, robô 100, 5 voltas, `Random.InitState(7)`: 23,73314 s.

### 86.2 Calibração

`SetupCalib.Run(0, 5)` com motor 8/3 · 8/4,5 · 10/5 (aceleração/final, %) e resposta 12 · 20 · 25%. Ficou 8/4,5 e 20%. Média das 27 combinações com a opção contra a média geral (negativo = mais rápido):

| Pista | Motor curto / longo: antes → agora | Chassi leve / pesado: antes → agora | Melhor combinação agora |
|---|---|---|---|
| Oval | −0,32 / +0,31 → **−0,94** / +0,80 | +3,27 / −2,56 → +2,21 / **−1,22** | curto/asa/macio/padrão −6,42% |
| Retas longas | +0,35 / −0,35 → +1,45 / **−1,26** | −1,46 / +1,58 → **−2,43** / +2,84 | longo/lisa/duro/leve −5,72% |
| Retas longas inclinada | −0,45 / +0,33 → **−1,21** / +1,36 | +1,50 / −1,92 → +0,89 / **−1,07** | longo/asa/macio/pesado −10,41% |
| Quadrado | −0,18 / +0,09 → **−0,35** / +0,25 | +2,69 / −1,34 → +2,62 / −0,40 (padrão −2,22) | curto/asa/macio/pesado −3,95% |
| Oval curto | −0,10 / +0,12 → −0,04 / +0,11 | −2,01 / +2,41 → **−2,96** / +3,93 | longo/lisa/macio/leve −4,26% |

- O motor agora vale cerca de 1% na volta: curto nas pistas de curva, longo nas de reta.
- O pesado deixou de ganhar em todas as pistas de curva (no Quadrado o chassi padrão é o melhor). O piloto de teste aproveita a folga da derrapagem; para gente o pesado vale mais que a tabela (52.3), por isso o leve ficou um pouco à frente no teste.
- Resposta 25% deixava o leve forte demais nas de reta (−3,07 e −3,41%) e o pesado quase sem vantagem (−0,7%).

### 86.3 Do zero a 95% da final

`RaceSim.Time95(su, ramp)`: v' = `Accel × su.Accel × (T − v)`, com T subindo em `ramp / Ramp`, passo de 1/240 s (não depende da final nem da escala). Com `ramp 0.5`: curto · leve **1,00 s** · padrão 1,14 s · longo · pesado **1,33 s** (antes 1,05 · 1,12 · 1,20). O cartão "Carro" mostra a linha "Do zero a 95% da final em X s (padrão Y s)". Meia barra: Final 8% (era 4%), Aceleração 10% (era 5%), Agilidade 20% (era 15%).

### 86.4 Robôs

`AiCar` continua com o chassi pesado. Para a IA o leve agora é o mais rápido (ela freia pelo limite e não sofre com a derrapagem), mas a deixaria até 1,2 s mais rápida por prova, e a carreira e o campeonato ficariam mais difíceis. Robô de qualidade 60 e 100, 5 voltas, média de 4 sementes, com o ajuste da IA (antes · agora com pesado · agora com leve):

| Pista | q60 | q100 |
|---|---|---|
| Oval | 24,81 · 25,40 · 23,71 | 23,08 · 23,27 · 21,85 |
| Retas longas | 23,49 · 23,12 · 23,05 | 22,60 · 22,81 · 21,40 |
| Quadrado | 15,31 · 15,65 · 15,82 | 14,53 · 14,94 · 14,02 |
| Oval curto | 13,35 · 13,53 · 13,11 | 12,51 · 12,91 · 11,71 |

Nenhuma saída, com qualidade 30, 60 e 90 e os três chassis.

### 86.5 Salto

Mesmo teste da 82.3 (gatilho em 100%, turbo o tempo todo), longo · lisa · duro · explosivo: chega a 20,42 no vão 1 (era 19,79) e voa 23,0 células no vão 3 (era 21,6); nível 10: 24,44 e 32,9. Nenhuma saída; o pouso segue a 42.

## 87. Um pilar por peça, no meio

As peças no alto tinham uma fileira de pilares a cada 1,25 célula (pista de 2: dois cilindros por fileira) ou a cada 1 célula (pista larga: três caixas e uma travessa), o que enchia a mesa de pilares. Agora cada peça no alto tem **um pilar só, no meio** (`TrackPieceView.PillarT = 0,5`) e no eixo da pista.

- **Pista de 2** (`BuildPillars`): cilindro de 0,16 de diâmetro (era 0,1), do tampo da mesa (`−Thickness`) até `ZSmooth(0,5) × LevelHeight − Thickness`.
- **Pista de 4, 6 e 8** (`BuildPillars4`): caixa de aço de `0,09 × 2 / k` (era 0,05) até `SurfaceY(0,5; 0) − 0,06` (loop e salto: até a base, `zIn × LevelHeight`), com a mesma travessa de borda a borda logo abaixo da pista.
- **Sem pilar** se `ZAt(0,5) < 0,25` (como antes, só que medido no meio da peça).
- **Sobre outra pista** (seção 58): `Portal` recebe só o lado 0 e o meio-diâmetro do pilar novo. Se o pilar cairia sobre uma peça mais baixa, vira pórtico como antes; se não cabe a viga, a peça fica sem pilar.
- **Teste** (`script eval`, "8 com ponte" na pista de 2 e de 4): 3 pilares em cada uma (reta curtinha e curva inclinada da subida, reta comprida da ponte), 3 travessas na de 4, 0 pórticos. O pilar da ponte fica a 1,74 célula da pista de baixo (antes havia 1 pórtico, de uma fileira que caía sobre ela). Compila sem erro. **O resultado não foi visto na tela.**

## 88. Idiomas: inglês, espanhol, francês, alemão e japonês

A interface tem seis idiomas: português (o original), inglês, espanhol, francês, alemão e japonês. A escolha fica em **Opções › Idioma** e vale **na hora**: `L.Escolhe` grava o código e zera a tabela, e o botão recarrega a cena (`SceneManager.LoadScene`), que monta a interface inteira de novo no idioma novo e volta ao menu inicial. A Steam desliga e liga de novo na recarga (`OnlineDestroy` e `OnlineBoot`), como no toggle de rede. Numa sala online os botões ficam travados ("Saia da sala para trocar o idioma."), porque a recarga derrubaria a sala. `L.AplicaFonte` também tira a Noto Sans JP da raiz do painel, que sobrevive à recarga, quando o idioma novo não é o japonês. Na primeira vez, o jogo usa o idioma do sistema (`Application.systemLanguage`), e qualquer idioma fora da lista vira inglês.

- **`Core/L.cs`**: o português é a chave. `L.T("Salvar")` procura a tradução na tabela do idioma e, se não acha, devolve o português. `L.F("Voltas: {0}", n)` é o `string.Format` com o modelo traduzido e a cultura do idioma (`L.Cultura`: `1,25` em pt/es/fr/de, `1.25` em en/ja; `BuilderPanel.Num` e as moedas usam essa cultura). `L.N("…")` só marca o texto para a lista, sem traduzir. Serve para inicializadores de campo e tabelas estáticas, que rodam antes de o PlayerPrefs poder ser lido. Quem mostra o texto usa `L.T(valor)`, como em `PieceDef.Name`, nas etiquetas da paleta, no `PieceUnlock` e nas frases da narração. As tabelas fixas de nomes (`LaneNames`, `CamModes`, `CarSetup.MotorNames`…) viraram propriedades `=> new[] { L.T(…) }`.
- **Tabelas**: `Resources/Idiomas/<código>.txt`, uma linha por texto, no formato português, TAB, tradução. `\n` e `\t` ficam escritos assim. O idioma fica no PlayerPrefs `autorama.idioma`.
- **Carreira**: `Career.Def` traduz, ao carregar, os nomes das regiões e das provas e as falas do rival. Os ids não mudam.
- **Online**: o servidor Node continua em português. O jogo passa por `L.T` os erros (`error`) e as mensagens do sistema no chat, então as frases fixas aparecem traduzidas e as que têm nome ficam em português. O nome da sala, o título do campeonato e o nome da pista sorteada vão do jeito que o host escreveu.
- **Japonês**: a fonte padrão não tem kanji. `L.AplicaFonte` cria um `FontAsset` dinâmico da **Noto Sans JP Regular** (`Resources/Idiomas/NotoSansJP-Regular.otf`, licença OFL em `NotoSansJP-LICENSE.txt`, 4,5 MB) e põe essa fonte na raiz do painel e na árvore do painel, por causa das listas suspensas. Isso só acontece com o japonês ativo. O negrito é sintetizado.
- **Ordinais**: `L.F("{0}º", p)` vira P3 · 3º · 3e · 3. · 3位 (narração, torre, resultado e minimapa).
- **`ferramentas/idiomas.js`** (Node, sem Unity) junta os textos de `L.T/L.F/L.N` dos scripts (fora de `Editor/`), os nomes e as falas do `carreira.json` e as frases fixas de `fail(…)`/`say(…)` do `servidor/servidor.js`:
  - `node ferramentas/idiomas.js`: quantos textos faltam e quantos sobram em cada tabela. Também avisa quando uma tradução não tem os mesmos `{0}` e as mesmas tags `<b>`, `<color>` e `<size>` do original. O formato depois do `:` pode mudar, como na data.
  - `faltam en`: lista os textos sem tradução. `junta en lote.txt`: a linha *i* do lote é a tradução do *i*-ésimo texto que falta. `limpa`: tira das tabelas as linhas que o jogo não usa mais.
- **Texto novo na interface**: escreva-o dentro de `L.T("…")` ou `L.F("…", …)`, sempre como um literal só, sem concatenar. Para plural, use dois textos, como `n == 1 ? L.F("{0} volta", n) : L.F("{0} voltas", n)`. Depois, traduza nas cinco tabelas (`faltam` e `junta`). Não passe por `L.T` ids, chaves de JSON e de lobby, classes da USS, nomes de GameObject nem propriedades de shader.
- **Glossário usado**: trilho = lane / carril / voie / Spur / レーン; etapa = round / ronda / manche / Etappe / ラウンド; bateria = heat / manga / série / Lauf / ヒート; manche (troca de trilho por tempo) = leg / tanda / relais / Durchgang / 走行; recolocar = reslot / recolocar / replacer / zurücksetzen / 復帰; bolha = body / carrocería / carrosserie / Karosserie / ボディ; carreira = career / trayectoria / carrière / Karriere / キャリア.
- **Teste**: 1.375 textos, e as cinco tabelas sem falta nem sobra (`node ferramentas/idiomas.js`). Por `script eval`, trocando `autorama.idioma`: "Salvar", "Voltas: {0}", "Tempo até 100%: {0} s" (com a vírgula ou o ponto do idioma), o nome da reta curta, o pneu macio e a região Clube saem certos nos seis idiomas. No Play com japonês, a raiz do painel e o título ("ビルダー") ficam com a fonte Noto, e `HasCharacters` não acha nenhum caractere faltando. Console sem erros. **A interface traduzida não foi vista na tela**: a captura do `game_view` não mostra o painel do UI Toolkit. As traduções foram feitas por IA, e a japonesa precisa de revisão por um falante nativo antes do lançamento.
- **Troca na hora** (88.1): o idioma muda logo no clique, como descrito acima. Teste no Play (`script eval` + `EditorApplication.Step`): depois de `L.Escolhe` + `LoadScene(0)`, os botões vieram "Rundkurs schließen (Q) / Abbrechen (Esc) / 2 Spuren" (de), "コースを閉じる (Q) / キャンセル (Esc) / 2レーン" (ja, com a fonte na raiz), "Close circuit (Q)…" (en) e "Fechar circuito (Q)…" (pt, sem a fonte japonesa). Console sem erros. A troca pela tela, clicando, e a reconexão da Steam depois da recarga não foram vistas.

## 89. Elo da partida rápida

- **O que faz:** a partida rápida (seção 62) tem ranking por número, o Elo do xadrez (o mesmo do Age of Empires). Todos começam com **1000**. O cartão Partida rápida mostra "Seu Elo: 1032 · 12 partidas" e, com a Steam, " · 57º de 4210 na Steam". No resultado da corrida, cada piloto com Elo ganha a coluna "Elo 1032 (+12)".
- **Conta** (`Core/Elo.cs`, puro): numa corrida de n carros, cada par é um duelo. Chegar na frente vale 1, atrás 0, mesma posição 0,5. Expectativa contra cada um: `E = 1 / (1 + 10^((Rb − Ra) / 400))`. Mudança: `K · Σ(S − E) / (n − 1)`, arredondada. Com n = 2 é o Elo comum do xadrez. `K` como na FIDE: 40 nas primeiras 30 partidas (`NewGames`), 20 depois e 10 a partir de 2400 (`HighRating`). O mínimo é 100 (`Min`).
- **Quem conta:** cada um entra na fila dizendo o seu Elo e quantas partidas tem (`NetOut.elo`/`eloj`). No servidor Node, o `mm` guarda isso na conexão (fora de 100–4000 vira 0) e o `snapshot` põe `elo`/`eloj` nos jogadores da sala `mm` (o segundo jogador fica com 0). Na Steam, vai nos dados do membro da fila (`elo` = "1032:12", lido por `EloOf` no `BuildRoom`). Tudo chega no `started` (`NetPlayer.elo`/`eloj`). No fim da bateria, cada cliente faz a mesma conta pela ordem de chegada (`Order()`) e grava **só a própria** mudança (`RaceController.Elo.cs`, `EloApply`). O Elo do jogador fica no `jogador.json` (`PlayerFile.elo`, `eloJogos`; `ChampFiles.PlayerElo`/`SavePlayerElo`). Ficam de fora da conta o segundo jogador do mesmo computador e quem não tem Elo (0).
- **Sair no meio:** quem sai da partida (`LeaveRoom`) depois da largada e antes do fim conta como último. Uma partida só conta uma vez (`eloApplied`). Cair a conexão sem sair não muda nada.
- **Steam** (`Online/Steam/EloBoard.cs`): placar `elo` (decrescente, numérico). A pontuação é o Elo e o detalhe 0 é o número de partidas. `Push` grava com `ForceUpdate`, porque o Elo também desce. `Pull` (na primeira vez que o cartão aparece e depois de cada `Push`) lê a própria linha (`GlobalAroundUser 0,0`), com a posição e o total. Se a Steam tiver um Elo com mais partidas que o daqui (jogou em outro computador), ele é adotado (`EloBoard.Adopt`).
- **Confiança:** veja 89.1. No servidor Node, o Elo dos outros continua sendo o que cada um diz (assinado no arquivo dele).
- **Teste:**
  - `script eval`: 1000 contra 1000 (K 40) dá +20/−20. Com 4 jogadores (1200 com 50 partidas em último, 1000, 1000 e 800), dá −16, +20, +7 e +6. 1500 contra 1500 com 40 partidas (K 20) dá +10/−10. `E(1200, 1000) = 0,760`. O `JsonUtility` lê `elo`/`eloj` do `started` e grava os do `mm`.
  - `npm test`: verificação nova "o Elo de cada um vai no started (fora da faixa vira 0)" e todas as antigas.
  - `OnlineSmokeTest` contra o servidor: 67 ok.
  - Recompilado sem erros. **Não testado:** uma partida rápida de verdade até o fim (a conta no resultado, o `jogador.json` gravado) e o placar da Steam.
- **Ainda não tem:** temporadas e fila por nível de Elo.

### 89.1 Elo protegido

- **Assinatura no `jogador.json`:** junto do `elo` e do `eloJogos` vai `eloSig`, os 16 primeiros caracteres hexadecimais do HMAC-SHA256 de `uid:elo:jogos` com uma chave do jogo (`Elo.Sign`). Ao ler (`ChampFiles.PlayerElo`), se a assinatura não bate, o Elo volta para 1000 com 0 partidas e sai um aviso no log. O número fica legível (não é cifrado): o que protege é a assinatura, e cifrar só esconderia o valor. Isso segura quem edita o arquivo, mas não quem descompila o jogo e acha a chave.
- **Na Steam, o placar é a fonte:**
  - **Próprio Elo:** o `Pull` lê a própria linha do placar `elo` e ela vale sempre (`EloBoard.Mine`), mesmo menor que o número daqui. Sem linha no placar e com partidas aqui, o número daqui sobe para lá (já passou pela assinatura).
  - **Adversários:** na largada (`EloStart`), quem tem SteamID entra com 1000 e o jogo pede o Elo de cada um ao placar (`EloBoard.Users`, `DownloadLeaderboardEntriesForUsers`). O que chega substitui o que cada um disse na fila; quem não está no placar fica com 1000 e 0 partidas. A resposta só vale na mesma sala. Se ela ainda não chegou no fim da bateria, a conta espera por ela (`eloWait`, `eloLate`), para todos fazerem a mesma conta. Antes, quem não tinha recebido a resposta calculava com 1000 e mostrava outro Elo no resultado. Se a leitura falha, a Steam cai ou o pedido passa de 15 s, ela volta vazia (`UsersLost`) e a conta segue com 1000. Sair no meio não espera.
- **Ainda não protege:** quem modifica o jogo pode gravar qualquer número no próprio placar, porque o próprio cliente grava. Para fechar isso, um servidor confiável teria que gravar o placar (Web API da Steam, placar "Trusted") depois de conferir o resultado. Está anotado no `docs/IDEIAS.md`.
- **Teste** (`script eval`, com backup e restauração do `jogador.json` de verdade): gravar 1234 com 7 partidas e ler de volta dá 1234:7. Trocar o Elo à mão para 2500 dá 1000:0. Trocar as partidas para 70 dá 1000:0. `Sign("x", 1000, 0)` e `Sign("x", 1001, 0)` dão assinaturas diferentes. Recompilado sem erros. **Não testado com a Steam de verdade:** o `Mine` e o `Users`.

## 90. Faísca da trança na velocidade máxima

- **O que faz:** quando o carro chega perto da própria velocidade máxima, saem estalos pequenos de faísca amarelo-clara embaixo da frente, no guia, como a trança de cobre no trilho. A primeira versão era azulada, maior e mais frequente; ficou estranha e chamava atenção demais. Fica em `RaceController.Vfx.cs` (`zap`) e só lê o `CarState`, então vale também no cliente online sem mudar o protocolo.
- **Quando liga:** `v ≥ 0,97 × máxima` liga e `v < 0,94 × máxima` desliga (`ZapOn`, `ZapOff`; a folga evita que pisque). A máxima é a do carro naquele momento, a mesma conta do `RaceSim`: `vmax × Speed × Top` do ajuste, × (1 + `Boost`) com o turbo apertado e com carga. Fica desligada no ar (salto), fora da pista e na pausa.
- **Como sai:** um `ParticleSystem` só, em espaço do mundo, com `Emit` por carro. A cada 0,45 a 1,1 s (`ZapGapMin/Max`) saem 1 ou 2 partículas de `ZapAt` (0,22 à frente, 0,015 de altura, no espaço do carro). A velocidade delas é de 20 a 60% da do carro para a frente (ficam para trás), ±0,6 para os lados e 0,1 a 0,4 para cima, × `Scale`. Têm vida de 0,06 a 0,14 s e tamanho de 0,012 a 0,02 × `Scale`, de branco-amarelado a amarelo-alaranjado, em modo `Stretch` (`velocityScale 0.012`), com o `sparkMaterial`.
- **Teste** (`script eval`, IA 100 sozinha, 3 voltas, sem turbo, fração do tempo no trilho):
  - **Oval:** a máxima não passa de 0,88 (0,92 com os mestres, 150), então nunca acende: as retas são curtas.
  - **Carreira:** nas pistas com retas longas, a IA fica acima de 0,94 de 15 a 59% do tempo (nacional-c1 59%, regional-1 48%, clube-c1 46%). Nas da garagem, de 0 a 5%.
  - Recompilado sem erros. **Não visto na tela:** o tamanho e o brilho das partículas no Play.

## 91. Duração estimada da pista no construtor

- **O que faz:** ao lado do selo de status, no topo da mesa, um chip com o tempo estimado, refeito a cada peça colocada, tirada ou mudada. Pista fechada: `Volta ≈ 20,0 s · 5 voltas ≈ 1:42` (o total some na corrida por tempo). Pista aberta: `Até a ponta ≈ 8,6 s`. Só a largada: o chip some.
- **Como estima** (`Race/LapEstimate.cs`, `LapEstimate.Run`): um `RaceSim` sem cena com um piloto IA de qualidade 100 (`Skill`), sozinho no trilho 1, sem turbo e sem batida, com `vmax`, `ramp`, `grip`, `halfGas` e `reslotTime` dos ajustes da corrida livre (`RaceSettings.Load()`). Passo de 1/60 s, no máximo 120 s (`MaxSecs`; passou disso, o chip some).
  - Fechada: corre 2 voltas; `first` é a 1ª (do grid) e `lap` a 2ª (lançada). Total = `first + (voltas − 1) × lap`, com as voltas da corrida livre.
  - Aberta: modo teste (seção 61); conta até o carro chegar na ponta e voltar ao grid (o `CarState` é trocado).
  - A IA sorteia erros com `UnityEngine.Random`: a conta usa a semente fixa `Seed 1234` e devolve o `Random.state` de antes. O mesmo número sempre, e o jogo não perde a sorte.
- **Quando refaz** (`BuilderPanel.RefreshEstimate`, chamado em `RefreshTableTools`): só quando `builder.Segments` é uma lista nova (o `TrackBuilder` monta uma a cada mudança) ou quando a `vmax` mudou.
- **Teste** (`script eval`, no Editor): na pista do rascunho (52 peças, fechada, 2 trilhos), 1ª volta 19,97 s e volta lançada 20,03 s, iguais nas duas rodadas, ~40 ms cada. As 20 primeiras peças como pista aberta: 8,62 s até a ponta, 7 ms. Textos traduzidos nas cinco tabelas. **Não visto na tela:** o chip no Play.

## 92. Carreira longa: lendas, jeito do piloto, cruzamento, eliminação, prêmios e a região Global

Antes, a carreira (41 provas, IA até 150) acabava em ~1 h: ~45 min de corrida, quase tudo na primeira tentativa, e o mestre 150 ainda era 2–9% mais lento que o piloto ótimo. Agora são **70 provas em 5 regiões** (210 estrelas).

**Lendas (IA 151–200, `RaceSim.AiDrive`, `AiMaxSkill = 200`):** a velocidade de cada curva vem da folga de derrapagem. No resto da curva a derrapagem enche `(r − 1) × SlipGain × Slip` por segundo, com `r = (v/limite)²`. A lenda entra a `v = limite × u`, com `(u² − 1)/u = folga × limite / (SlipGain × Slip × resto)`: curva curta deixa entrar bem acima do limite. Folga `LegendLo 0,55 → LegendHi 0,86` (151 → 200), sorteada a cada 1,2 s com a variação da IA; a derrapagem de agora só pesa na curva em que o carro está (`aiK`, `aiRest`: a curva à frente até `AiLook + LegendTail 8` células). Saltos e loop como o mestre 150. De 1 a 150, nada muda (o sorteio extra só existe na lenda).

| pista (volta, 4 voltas, sem turbo) | ótimo | 150 | 175 | 200 |
|---|---|---|---|---|
| garagem-3 | 3,23 | 3,36 | 3,16 | 3,15 |
| garagem-5 | 4,36 | 4,79 | 4,35 | 4,30 |
| clube-3 | 5,18 | 5,41 | 5,36 | 5,23 |
| nacional-3 | — | 9,70 | 9,48 | 9,36 |

Sem saídas. Nas pistas de salto e loop a lenda ganha pouco do mestre (o salto e o loop seguem `JumpAi` e `LoopAi`).

**Turbo da IA:** mestres e lendas usam também na saída da curva (`need > v × (1 + Boost)` e abaixo da máxima com turbo) e para se defender com alguém a menos de 2 células atrás (`Pressed`); o constante não usa para defender. De 1 a 100, só na reta longa, como antes.

**Jeito do piloto** (`RaceSim.aiStyle`, `Career.Style`; `PilotoDef.estilo`, `NodeDef.rivalEstilo`, `Pilot.style`): agressivo (coragem +0,015, folga +0,05, erro ×2), constante (variação ×0,4, erro ×0,3, folga −0,03), nervoso (com alguém a 1,5 célula atrás, erro ×6 e variação ×2). Adversários sem nome revezam os 4 jeitos pelo número do carro (`Career.StyleOf`). Fora da carreira o jeito volta a 0 (`CareerLeave`, mapa).

**Cruzamento (troca de faixa) — IA cede a vez** (`RaceSim.CrossYield`, vale em todos os modos): todos os trilhos passam pelo meio da peça. Com outro carro (de outro trilho) chegando ao meio a menos de `CrossGap 0,35` s, quem não tem a vez segura em `v × CrossLift 0,6` (nunca abaixo de `CrossFloor 2` × Speed: dois cedendo um ao outro travavam a prova). A vez é de quem chega antes; empatados, de gente, depois do carro de número menor. Não cede na rampa de salto, com salto à frente nem com alguém colado atrás no mesmo trilho. Teste (8 provas, IA 50–150 misturada, batidas nos 5 primeiros segundos): clube-2 5,8 → 0; regional-c2 6,8 → 2,0; nacional-5 13,8 → 1,5; clube-c2 2,3 → 1,0. **Ainda não resolvido:** nacional-c4 (`L J X …`): as batidas vêm do pouso dos 8 carros juntos no salto da largada, antes do cruzamento.

**Carro da IA** (`RaceController.AiCar(pista, semente)`): cada piloto escolhe o seu pela pista (de curva: curto·asa·macio; de reta: longo·lisa·duro), em cada peça a opção da pista em 55%, o padrão em 25% e a outra em 20%; turbo e modelo sorteados. Semente `SeedOf(id, n)` (FNV-1a): no campeonato offline é campeonato + piloto + etapa (antes todos tinham o mesmo carro); na carreira, prova + carro. Rivais e pilotos com nome usam o carro do `carreira.json`. Corrida livre: o carro de cada vaga continua o que o jogador escolhe.

**Níveis da garagem da IA** (`RegionDef.nivelIA`, `Career.AiCar(carro, região)`: as 5 trilhas no nível): Garagem 0, Clube 2, Regional 5, Nacional 8, Global 10 (o jogador pode ter 3, 6, 8, 10, 10). Aplicado na hora de correr (os `lv*` não vão para o save).

**Provas novas:**
- `eliminacao` (regra de desafio, `NodeDef.intervalo`, `voltas` 50): a cada `intervalo` s o último da `Order()` sai (`sim.present = false`). Se é o jogador, a prova acaba com ele na posição em que saiu (`kElimPos`, `terminou = true`); se sobra só ele, 1º. Objetivos ao vivo com a contagem. Nome na tela: Sobrevivência.
- Objetivo `lider` (`ResultadoCorrida.lider`): segundos na frente (`kLeadT`, pela diferença de `sim.t`).
- Resistência (15–20 voltas) e Perseguição (`atrasada` de 3,5–4 s contra um piloto forte): só dados.
- `Objetivo.dono`: "Bater o recorde de Felix Badar (7,73)" — os ouros dos relógios da Nacional e da Global.

**Campeonatos:** cada região tem uma copa no meio (exigida para o rival: `rival.depois = [copa]`), um convite (`NodeDef.minEstrelas` na região: Clube 27, Regional 33, Nacional 36, Global 36) e a final (o último nó, que abre a próxima: `Career.IsFinal`). Baterias por tempo mais longas (Clube 120 s, Regional 160, Nacional 200, Global 240).

**Prêmio por posição** (`NodeDef.premio`, `Career.Purse`, `PursePart = 1 · 0,6 · 0,4 · 0,25 · 0,15 · 0,1 · 0,06 · 0,04`, arredondado a 10): pago **toda vez** que o campeonato acaba, metade na sequência da mesma prova (como a corrida). Prêmios do 1º: Copinha 300, Copa Garagem 600; Copa do Clube 500, Convite 900, Taça 1000; Interior 800, Convite 1400, Copa Regional 1600; Capitais 1200, Convite 2000, GP 2500; Copa Global 2500, Lendas 3500, Mundial 5000. O bônus de campeão da região (`ChampPrize`, + 3000 da Global) só vale na final. Cartão mostra "Prêmios: 1º ◎ … · 2º …"; o resultado, "Prêmio do Nº lugar".

**Região Global** (8 faixas, `estrelasAbrir 130` das 168 anteriores + campeão nacional; `StarsBefore`): 14 provas, IA 170–200, rival **Felix Badar** (IA 200, melhor de 5, `global-8`), Copa Global, Lendas (convite) e o Mundial (5 etapas). Felix aparece antes no convite da Nacional (IA 192) e como dono dos ouros dos relógios nacionais. Pistas `global-*` e `mapa-global` (`CareerTracks`, 65–117 células; `global-7` é um oito com cruzamento de retas no chão, seção 63). Para desenhar: `CareerTracks.Probe("…")` diz onde a ponta acaba, sem o Q.

**IA das regiões:** Garagem 35 → 98, Clube 102 → 130, Regional 120 → 148, Nacional 145 → 172 (+ Felix 192), Global 170 → 200. Voltas: +1 a +2 por prova.

**Relógios:** bronze = volta média da IA (Garagem 90 · Clube 110 · Regional 125 · Nacional 140 · Global 160), no mínimo ouro × 1,08; prata = 130 · 150 · 165 · 175 · 190, no mínimo ouro × 1,04; ouro = o menor entre o antigo e a lenda (165 · 175 · 185 · 195 · 200 × 0,99). Garagem-2 4,04 · 3,57 · 3,43; garagem-6 5,38 · 4,76 · 4,51; clube-2 5,12 · 4,77 · 4,59; clube-6 5,21 · 4,92 · 4,52; regional-2 9,69 · 9,33 · 8,97; regional-6 7,41 · 7,13 · 6,86; nacional-2 8,35 · 8,04 · 7,73; nacional-6 8,02 · 7,73 · 7,43; global-2 18,04 · 17,37 · 16,70; global-6 15,16 · 14,60 · 14,04.

**Teste (Play, `CareerPlaytest`, que agora roda o `CareerTick` a cada passo nas provas de eliminação e liderança; save 3 de teste apagado, save 1 conferido igual):**
- Garagem, IA 165 no lugar do jogador, nível 3: ★★★ em tudo menos garagem-6 (★★).
- Clube, nível 6: mestre 150 perde a Marina (1×2) e o convite fica em ★★; lenda 175 ganha quase tudo.
- Regional, 165, nível 8: ★★★ quase tudo; Largada Pesada 0★, convite ★★.
- Nacional, 180, nível 10: perde a Serra, a eliminação, a resistência, o Rei, a Copa das Capitais (3º) e o convite do Felix (2º); campeão do GP com 3/4.
- Global, 195, nível 10: 3º no Autódromo, 5º na eliminação e na resistência, 2º na Copa Global, 3º nas Lendas e no Mundial.
- **Correções depois do teste:**
  - **Felix:** a 195 venceu o Felix (200) por 3×0. Sem turbo, os dois empatavam na global-8: nos saltos e no loop, as lendas param no mesmo limite. Com turbo, ganhava quem vinha atrás (o handicap da seção 79). Agora o Felix tem a garagem no nível 11, um a mais que o máximo à venda (`NodeDef.rivalNivel`, `PilotoDef.nivel`, `Pilot.nivel`, até `Career.MaxNivelIA 15`). Duelo de 6 voltas com turbo, 6 provas por trilho, contra a 195 no nível 10: no nível 10 o Felix vence 1 de 12; no 11, 6 de 12; no 12, 10 de 12. Ele fica entre os melhores, sem ser imbatível. Na região inteira: série 3×1 para a 195.
  - **Chicane antes do salto:** na Serra do Mundo e na Serra Nacional (`Md Me Md Me J2`), a IA saía uma vez por volta. Eram duas causas. Primeiro, a lenda contava a folga curva a curva, e na chicane a derrapagem não tem reta para baixar: agora curvas encostadas contam como uma só (`aiRest`). Segundo, com o salto à frente, o mestre não freava forte nem pela curva antes da rampa: agora não freia forte só pelo salto (`needCurve`). Sozinha, a IA de 125 a 200 faz 0 a 0,3 saída por prova em global-3, nacional-7, nacional-4, nacional-2, regional-2, global-8 e global-c5 (antes, 4 na global-3 e na nacional-7). As voltas das pistas sem chicane não mudaram.

## 93. Bolha Fórmula: a quarta bolha, do campeão do Mundial

Uma **quarta bolha** (`CarSetup.bolha = 3`, `CarBody.Formula`), com física própria e equilibrada: um pouco da asa e um pouco da lisa. Ela abre para quem for campeão (★★) do Mundial (`global-mundial`) em algum save (`Progresso.FormulaOk`, `FormulaNo`) e vale em todos os modos. Na garagem da carreira não se compra nem tem níveis (`CarShop.HasOpt`, `Level` e `CanBuyLevel` com opção > 2).

- **Física** (`CarSetup.FormulaAero 0.0125`, `FormulaTop 0.01`): aderência × (1 + 0,0125 × (v/vmax)²) e final × 1,01. Os níveis da carreira não valem para ela (`Lv` dá 0).
- **Calibração** (`SetupCalib.Drive`, as 27 combinações de motor, pneu e chassi com cada bolha; média contra a média das três antigas e a melhor volta):

| Pista | Asa | Lisa | Fórmula 1,75% / 1,5% | **Fórmula 1,25% / 1%** | Melhor volta: asa · lisa · Fórmula |
|---|---|---|---|---|---|
| Oval | −1,09% | +0,29% | +0,01% | +0,15% | 10,600 · 10,783 · 10,683 |
| 8 com ponte | +1,12% | −1,78% | −0,86% | −0,29% | 14,200 · 13,667 · 13,950 |
| Retas longas | +0,98% | −1,49% | −0,64% | −0,22% | 11,350 · 11,083 · 11,183 |
| Retas longas inclinada | −1,48% | +1,12% | −0,57% | −0,55% | 9,217 · 9,167 · 9,200 |
| Quadrado | −1,19% | +0,64% | −0,53% | −0,15% | 7,100 · 7,200 · 7,083 |

  Com 1,75% / 1,5% a melhor combinação de Fórmula ganhava da asa por 4% no Quadrado. Com 1,25% / 1%, ela fica em segundo na média em todas as pistas e a melhor volta só empata com a asa no Quadrado (0,2%, dentro do ruído). A asa continua a das curvas e a lisa a das retas. Com 1% / 0,75% ela passava a perder do padrão no Quadrado.
- **Desenho** (`CarView.BuildFormula`, low-poly por código, um modelo só, "Fórmula Mundial"): monocoque de bico fino, pontões, assoalho escuro, tampa do motor com tomada de ar, capacete na segunda cor com viseira, halo, asa dianteira de ponta a ponta com dois planos e placas, asa traseira de dois planos na altura do meio (y 0,18), braços da suspensão e rodas descobertas (z = 0,15). Capacete e viseira se chamam "Teto" e somem na primeira pessoa. `CarView.ModelsOf(bolha)`: 3 modelos nas outras, 1 na Fórmula.
- **Cartão Carro:** a linha Bolha ganha no fim, na mesma linha (asa · padrão · lisa · Fórmula), o botão Fórmula, com 🔒 e a dica "Seja campeão do Mundial na carreira para abrir." até abrir. A garagem da carreira continua com as três de sempre.
- **Online:** a Fórmula vai como bolha 0 com o modelo 3 (que não existe), então o código continua cabendo (`CarCode`, `CarOf` até 24 × 81). Quem tem a versão antiga vê um carro padrão (modelo 2) com a física da Fórmula vinda do host.
- **Servidor Node:** o `in` cortava o código do carro em 162, então o turbo e o modelo de um visitante nunca chegavam ao host pelo servidor (pela Steam chegavam). Agora o corte é 1944. `npm test` passa.
- **Carreira:** de Fórmula correm o Felix (rival e campeonatos), as lendas do Mundial e das Lendas e, na Copa Global, a Sofia e a Aiko. O resultado do Mundial mostra "bolha Fórmula" ao abrir.
- **Teste:** foto (renderização à parte no Play) e corrida de 6 carros na oval com a Fórmula. Textos nas cinco tabelas. **Não testado:** abrir de verdade, ganhando o Mundial.

## 94. Carteira, save único, mesa e pagar a pista

Os jogadores montavam pistas enormes desde o primeiro minuto. Agora o construtor tem progressão: o tamanho da mesa se compra e a pista se paga com as moedas da carreira.

- **Carteira** (`Profile/Carteira.cs`, `autorama/carteira.json`) é do jogador, não do save. Guarda:
  - as moedas e a garagem do carro (antes ficavam em `CareerSave.moedas`/`garagem`, que agora só são lidas na migração);
  - o nível da mesa e quanto já pagou por cada pista (`pagas`, lista `Qtd`: arquivo da biblioteca → moedas);
  - **editar pista paga só a diferença:** ao salvar, `Pay` cobra `custo − Pago` e, se o custo caiu, devolve `Devolve = min(Pago − custo, gastas)`; `pagas` vira o custo novo e `gastas` (moedas que saíram de fato da carteira por aquela pista) soma o cobrado menos o devolvido. Pista sem registro em `pagas` (salva antes da carteira, ou baixada do online) conta como paga pelo custo do arquivo na biblioteca (`TrackLibrary.LoadKey`), com `gastas` 0: acrescentar paga só o novo, tirar não devolve o que veio de graça. O painel mostra "A pagar ao salvar" ou "Volta ao salvar". Teste (`script eval`, carteira em memória): custos 600 → 750 → 500 → 0 → 300 dão paga 600, paga 150, recebe 250, recebe 500, paga 300. Salvar com outro nome é pista nova (paga inteira).
  - as melhores estrelas de cada prova de sempre (`estrelas`) e a região mais adiantada (`regiao`). Essas estrelas servem para três coisas: a estrela já paga não paga de novo (`paid` em `RaceController.Career.cs`), peças e modelos abertos continuam abertos e `Progresso.Scan` passa a ler daqui.
  - `Career.Save` chama `Carteira.Sync` e `Carteira.Save`.
- **Moedas iniciais:** `Carteira.Inicial 1000`, para quem cria a carteira do zero (sem `carteira.json`). Quem vem de um save antigo fica com as moedas dele (migração).
- **Save único:** `Career.Slots = 1`. A tela da carreira mostra Começar/Continuar e "Recomeçar do zero" (dois cliques). `Career.Delete` copia o save para `.bak` e apaga. Moedas, garagem, mesa e pistas pagas ficam.
- **Migração** (só quando ainda não existe `carteira.json`):
  - fica o save com mais estrelas, que vira o `carreira-1`; o 1 de antes vai para `.bak`;
  - as moedas e a garagem vêm desse save;
  - as estrelas vêm de todos os saves (o que estava aberto continua aberto).
- **Mesa** (`Carteira.Mesas`): a pista inteira precisa caber num quadrado do tamanho da mesa (`TrackBuilder.BoardLimit`; `Fits` mede a caixa da pista).

  | Mesa | Células | Preço | Abre na região |
  |---|---|---|---|
  | pequena | 20 | grátis | — |
  | média | 35 | 1.500 | Clube |
  | grande | 55 | 4.000 | Regional |
  | Salão | 80 | 9.000 | Nacional |
  | Sem limite | 120 (o `BoardMax`) | 20.000 | Global |

  Cada mesa só se compra depois da anterior.
- **Sem estoque nem kit** (até a versão de antes havia estoque por tipo, kit grátis e preço subindo 5% por unidade; saiu tudo). Toda peça pode ser colocada no construtor, e a pista é paga **ao salvar**.
  - Preço base (`Carteira.Pecas`), fixo: curtinha 10; reta curta e meia curva 15; curva longa 20; reta comprida 25; curva em C e curva curta inclinada 30; curva longa inclinada e rampa 40; C inclinada e cruzamento curto 50; cruzamento 60; salto 250; loop 400. Peça com subida ou descida custa como rampa; a largada não custa.
  - **Peça que a carreira ainda não abriu** (`PiecePrice.Mult`): pode ser usada, mas custa ×3 (`LockMult`) se abre na região em que o jogador está, mais ×2 (`RegionMult`) por região à frente (`Career.RegionOf` do nó que abre o grupo − `Progresso.RegionReached`). Rampa usa o grupo "rampas"; salto de vão 2 e 3 vale o mais caro entre "salto" e "salto-grande". Peça aberta: ×1.
- **Pagar ao salvar** (`TrackBuilder.SaveGate` = `Progresso.PaySave`): `SaveTrack` cobra `custo − já pago` pela pista (`Carteira.APagar`, chave `TrackLibrary.Key(nome)`, o nome do arquivo). Sem moedas, não salva e avisa "Faltam N moedas para salvar esta pista.". Salvar de novo cobra só o que passou do já pago; tirar peça não devolve. O bloco de salvar mostra "Salvar custa N (você tem M)." ou "Já paga: salvar não custa nada.", e o Resumo mostra "A pagar ao salvar" quando é diferente do custo.
  - Montar, correr no rascunho e o Q não cobram. O Q (`TrackCloser.Allowed`) usa só peças abertas.
  - `Progresso.ApplyGate` liga a mesa e o pagar. O construtor da carreira (`StartBuild`) e o "Desbloquear tudo" desligam os dois. O "Correr nesta pista" da mesa continua só com os dois desligados, como antes.
  - Paleta: o preço do cartão já vem multiplicado; a dica da peça fechada diz em que prova abre e o multiplicador.
- **Loja:** a tela "Peças e mesa" do menu inicial ficou só com as moedas e as 5 mesas.
- **Balanço:** prêmio de campeonato (`premio` no `carreira.json`) × 1,5; estrelas 75/100/150; campeão de região 800/1.200/2.000/3.000/5.000. Uma passada completa paga ~67.000. Os gastos somam ~89.000: garagem 42.500, mesa 34.500 e um estoque grande ~12.000. Quem quer tudo repete campeonatos, que pagam toda vez.
- **Teste (`script eval`):**
  - preço com o jogador na região 2 (Desbloquear tudo desligado): reta curta 15, inclinada 40, salto 250 (abertos, ×1); loop 2.000 e salto de vão 3 1.250 (região 3, ×5);
  - pagar: pista de 500 com 1.000 moedas → paga 500; de novo → 0; a mesma com custo 650 → 150; custo 5.000 → "Faltam 4000 moedas…" (carteira restaurada depois);
  - na mesa de 20, uma reta de largada mais 8 retas curtas cabe e a 9ª não;
  - preços: reta curta 15 (5 por 80), loop 400;
  - a migração rodou nos dados reais (6.655 moedas, região 2, 22 provas com estrelas).
  - **Não testado na tela:** a loja nova, o Recomeçar e a mudança de mesa no Play.

## 95. Custo das peças e salvar em destaque

Construir é livre; a pista é paga ao salvar (seção 94).

- **Preço da peça** (`Core/PiecePrice.cs`): é o preço base (`Carteira.Pecas`, seção 94) vezes o multiplicador da peça ainda fechada (`Mult`). Peça que sobe ou desce custa como rampa (`Carteira.Key`) e a largada não custa nada. `PiecePrice.Total` soma a pista e `Money` formata como na loja (`◎ 1.234`).
- **Paleta:** cada cartão mostra o preço no canto de cima, à esquerda (`.tile-price`, cor de destaque). A tecla continua à direita.
- **Salvar em destaque:** no topo da aba Construtor, um bloco com borda de destaque (`.save-cta`) é o único lugar de salvar (Minhas pistas ficou só com a lista). De cima para baixo, ele traz: "Suas moedas: $ N" (`Carteira.D.moedas`, atualizado em `Carteira.Changed`), o campo do nome ("Nome da pista"), o botão grande "Salvar pista" (40 px) e, "Custo da pista: $ N", atualizado a cada mudança (em `DrawSummary`). Ele só aparece no construtor (fica dentro do `buildBox`). O Resumo ganhou a linha "Custo", e o aviso ao salvar diz o custo.
- **Nome obrigatório:** sem nome, `SaveTrack` não salva. Ele avisa "Dê um nome à pista antes de salvar.", deixa o campo com borda vermelha (`.name-field--falta`) e põe o foco nele. A borda sai quando o nome é escrito.
- **Mesa no construtor:** logo abaixo do bloco de salvar, a seção "MESA" (`DrawMesa`) mostra a sua mesa e a próxima, com o botão "Comprar · ◎ N" (`Carteira.BuyMesa` e depois `Progresso.ApplyGate`). O botão fica apagado, com o motivo embaixo, se faltam moedas, se a região ainda não abriu ou se falta a mesa de antes. A seção aparece sempre. Com o Desbloquear tudo, ela avisa que a mesa está sem limite e a compra continua valendo para quando ele for desligado. O construtor da carreira esconde o painel inteiro. É redesenhada em `Refresh` e em `Carteira.Changed`. Os valores usam `◎` e `L.Cultura`, como na loja.
- **Ctrl+S** salva (fora da corrida e sem estar digitando). Está no `AllKeys`.
- **Nova pista no topo:** o botão "Nova pista" (`.new-track-btn`) é o primeiro item do construtor, em cima do bloco de salvar (saiu da linha de Minhas pistas).
- **O oval vem na biblioteca:** o botão "Exemplo: oval" saiu (também da lista de pistas da corrida). `TrackLibrary.List` chama `GiveOval`: com a biblioteca vazia, salva o oval (`oval.json`) e o marca como pago (`Carteira.Dar`, custo 205). Volta se o jogador apagar todas as pistas. O "8 com ponte" continua como exemplo na corrida.
- **Teste:** compila; o custo da pista aberta foi conferido por `script eval`. Não foi visto na tela.

## 96. Moedas em todos os modos e carreira zerada

A carreira continua sendo onde mais se ganha; corrida livre, campeonato offline e online também pagam, um pouco por corrida terminada (`Race/RaceController.Coins.cs`).

- **Quando:** `SetResult` chama `PayRace` uma vez por resultado (`coinSig` = a assinatura do resultado), só com `sim.phase == Done`. A carreira não passa por aqui (tem o prêmio dela, seção 78). O ganho aparece num toast e numa linha "+N moedas" (`.res-coins`) embaixo da classificação.
- **Na tela:** a linha embaixo da classificação (`earnNote`) diz o ganho e o limite: "+N moedas · hoje no online: X de 3.000 (depois, metade)", "… hoje fora do online: X de 2.000", "Limite do dia fora do online (2.000) atingido…" ou "Sem pilotos IA na pista: esta corrida não dá moedas." (cinza, `.res-coins--none`).
- **Peça cara no construtor:** o cartão da peça ainda fechada mostra "×N · ◎ preço" em laranja e a borda laranja (`PriceLabel`, `.tile--caro`, `.tile-price--caro`).
- **Quem recebe:** online, o meu carro (`IsMyLane`, `pl[k].id == myId`); offline, a pessoa mais bem colocada.
- **Online** (partida rápida e cada bateria do campeonato online): `OnBase 40` + `OnPerHuman 20` por pessoa que ficou atrás (IA e o 2º jogador do mesmo computador não contam).
- **Offline** (corrida livre e campeonato offline): `OffBase 5` + `OffPerAi 10` × qualidade/100 por IA que ficou atrás. Sem IA na pista, não paga (dois amigos no mesmo teclado não farmam).
- **Duração:** × tempo do meu carro / `FullTime 120 s`, entre `MinShare 0,25` e 1.
- **Limite do dia** (`CarteiraData.dia`, `hojeOn`, `hojeOff`): online paga cheio até `OnDay 3.000` e metade depois; offline para em `OffDay 2.000`.
- **Exemplos:** partida rápida de 4 (4:00), em 1º: 40 + 3 × 20 = 100. Corrida livre de 3 min contra 3 IAs de qualidade 60, em 1º: 5 + 3 × 6 = 23.
- **Carreira zerada** (`Progresso.Zerou`, campeão do Mundial: a mesma condição da bolha Fórmula, seção 93): o construtor fica sem limite. `ApplyGate` tira a mesa (`BoardLimit 0`) e o pagar (`SaveGate null`), `PiecePrice.Mult` volta 1 para tudo, e a seção MESA avisa "Carreira zerada: mesa sem limite, peças e pistas de graça.".
- **Teste (`script eval`, carteira restaurada):** online 100 com o dia zerado → 100; com 2.950 já ganhos → 75 (50 cheio + 25 pela metade). Offline 300 → 300; com 700 → 100; depois → 0 (teste com o limite de 800 da época; hoje é 2.000). Não visto na tela; a corrida inteira não foi jogada.

## 97. Cosméticos: enfeites soltos na mesa

Aba **COSMÉTICOS** na paleta de baixo do construtor: árvores, pedras e o que vier depois, soltos na mesa (fora da grade). Não mexem na corrida, na física nem na identidade da pista (os recordes continuam os mesmos); só somam no custo da pista.

**Catálogo** (`Core/EnfeiteCatalog.cs`, asset `Resources/Cosmeticos/Catalogo.asset`): cada item (`EnfeiteDef`) tem `id` (vai no JSON; não muda depois de lançado), `nome` e `grupo` (português, passam por `L.T`), `prefab`, `preco` e `altura` em células (1 célula = largura da pista). O tamanho no mundo sai da altura: `células por metro = altura / altura do modelo × esc`; a pegada no chão (raio), das bordas do modelo (`TrackBuilder.Measure`, uma vez por item). **Asset novo:** importe o pacote, acrescente um item no Catalogo.asset pelo Inspector e ponha o nome e o grupo no `Textos` do `EnfeiteCatalog` (para o `ferramentas/idiomas.js` achar) e traduza.

| id | Modelo (POLYGON Nature, Synty) | Grupo | Altura (células) | Preço |
|---|---|---|---|---|
| `arvore-redonda` (nome: Árvore frondosa) | `SM_Tree_Generic_01` (o `SM_Tree_Round_01`, de copa lisa, destoava das outras; o id ficou o de antes) | Árvores | 3,0 | 80 |
| `pinheiro` | `SM_Tree_Pine_01` | Árvores | 3,6 | 80 |
| `betula` | `SM_Tree_Birch_01` | Árvores | 3,2 | 80 |
| `arvore-seca` | `SM_Tree_Dead_01` | Árvores | 2,6 | 60 |
| `pedra` | `SM_Rock_01` | Pedras | 0,7 | 30 |
| `pedrinha` | `SM_Rock_Small_01` | Pedras | 0,35 | 15 |
| `pedregulho` | `SM_Rock_Boulder_01` | Pedras | 1,2 | 50 |
| `monte-de-pedras` | `SM_Rock_Pile_01` | Pedras | 0,6 | 40 |

O pacote fica em `Assets/PolygonNature` (materiais já em URP: SimpleLit e o PolygonTrees.shadergraph).

**JSON da pista** (`TrackSave.enfeites`, lista de `EnfeiteSave { id, x, y, h, esc }`): no formato herdado, y para baixo (`y = mesa.h − z`) e ângulo horário (`h = −giro`). `esc` é a variação de tamanho (0,9 a 1,1, sorteada ao pôr). Pista sem o campo abre com a lista vazia; id que o jogo não conhece fica de fora (`TrackSave.Enfeites()`). Vai junto pelo online como o resto do JSON (dentro do `MaxTrackJson`).

**Construtor** (`Builder/TrackBuilder.Enfeites.cs`, parcial do `TrackBuilder`):
- Clicar no cartão **arma** o item (`Arm`); o modelo acompanha o mouse (`ShowArmed`) e o clique na mesa põe (`PlaceArmed`, giro sorteado em passos de 45° e tamanho 0,9–1,1). Continua armado para pôr outros; Esc ou uma peça da pista desarma.
- Clicar num enfeite seleciona (disco da cor da seleção embaixo); arrastar move (`MoveEnfeite`, entre `BeginEdit` e `EndEdit`); **R** gira 45°; **Delete/Backspace** tira; **Esc** solta. Com enfeite armado ou selecionado, essas teclas são do enfeite (o R não gira a largada).
- **Onde pode:** dentro da mesa e longe da pista: a distância do centro até a linha central (amostrada a cada 1/32 de peça, em todos os níveis) ≥ `0,5 + 0,6 × raio` (`TrackHalf`, `FootShare`).
- **A pista ganha:** peça nova, o Q ou arrastar a pista por cima de um enfeite tira o enfeite e avisa (`DropCovered`, em `Commit` e `EndEdit`); o desfazer devolve.
- Tudo entra no desfazer e no rascunho (`ToSave`/`Apply`). A mesa que cresce para a esquerda ou para baixo empurra os enfeites junto com a pista (`GrowBoard`).
- Desenho: o prefab instanciado embaixo da raiz da pista (escala da pista de 4, 6 e 8 junto), base no tampo, sem os colliders do pacote e com um `BoxCollider` próprio para o clique. Itens com altura < 1 célula não fazem sombra.

**Corrida:** os enfeites aparecem; a mesa recortada (`RaceArea`, seção 28.2) cresce para cobrir os enfeites também.

**Preço:** `PiecePrice.Total(peças, enfeites)` e `PiecePrice.Total(TrackSave)` somam o `preco` do catálogo, sem multiplicador de carreira. O pagar ao salvar (`PaySave`), o já pago (`Carteira.Pago`) e o RESUMO do construtor usam o total com os enfeites.

**Teste (Play, rascunho com backup e restaurado):** pinheiro posto em (1,5; 4,5) → JSON `{'id':'pinheiro','x':1.5,'y':72.5,'h':135,'esc':1.08}` e volta igual (pos e giro); pedra em cima da pista recusada; girar −135 → 270 e desfazer volta −135; custo da pista 505 → 775 com 3 pinheiros e 1 pedra (3×80 + 30); RaceMode sem erro. Na tela (vista 3D): a aba com os 8 cartões e os modelos na mesa. Pedra posta 8 células à frente da largada e 4 retas compridas por cima: a pedra sai com o aviso. Não testado: o online com duas máquinas.

## 98. IA até 200 fora da carreira

Os jogadores achavam a IA fácil. Antes de mexer, a IA foi medida contra a física (IA sozinha, `CareerCalib`):

- A lenda 200 já anda no limite: empata ou bate o piloto ótimo do `SetupCalib` (garagem-3 3,15 × 3,23; clube-3 5,24 × 5,18) e os fantasmas do jogador com o mesmo carro e regras (Pista 17 4,80 × 4,77; Oval 2.0 11,98 × 11,70; Tunak 14,22 × 15,45; Mizuka 14,45 × 17,49).
- Duelo lenda × lenda, 12 provas de 6 voltas com turbo, uma mudança de cada vez: salto até 30% mais rápido (`JumpAi`) < 2% na volta; regra de turbo (só reta, sem defesa, sem turbo) ±0,2 s; sem erro de propósito ~0,1 s; folga `LegendHi` × 1,1 ~0,1 s. Nada disso ficou.
- Os recordes online das pistas largas (Oval 2.0 9,56, Pista 1 13,73) são de builds antes das mudanças de velocidade de 18/11; hoje nem o piloto ótimo chega perto.

**A mudança:** a corrida livre (`PilotSlot.skill`, `RaceSettings.botSkill`, cartão "Robô") e o campeonato offline (`Pilot.skill`, `ChampFiles.Clean`, formulário do piloto) iam só até 100, 15–20% mais lento que o ótimo. Agora vão até `RaceSim.AiMaxSkill` (200): 101–150 mestre, 151–200 lenda, a mesma IA da carreira. `Champ.SkillWord` ganhou "Mestre" (101–150) e "Lenda" (151–200). As moedas por IA continuam contando até 100 (`RaceController.Coins`). Saves antigos não mudam (o limite só subiu).

Teste: `RaceSettings { botSkill = 200 }.FixSlots()` → vaga 2 com 200; oval sozinho: IA 100 4,67 · 150 4,00 · 200 3,68.

## 99. Peças novas: meia curva em C, muro de parede, parafuso e fechada

Quatro peças novas no catálogo (`Core/Pieces.cs`), com ids novos no JSON. Os ids e a identidade das peças antigas não mudaram: oval `a34f4cb9` e 8 com ponte `81546106`, conferidos por `PecasTeste.Run`.

| Peça | id | Medidas | Tecla |
|---|---|---|---|
| Meia curva em C | `meia-curva-c` · `meia-curva-c-inclinada` | 90°, raio `raio`·0,5 (1 a 3 fileiras), com `sentido` | Y · I (inclinada: O · A) |
| Muro de parede | `muro` | reta de 6 células, com `sentido` | W · S |
| Parafuso | `parafuso` | reta de 8 células, com `sentido` | Vírgula · Ponto |
| Fechada | `fechada` | reta de 4 células | Z |

Muro, parafuso e fechada são `GroundOnly`: não sobem nem descem de nível, mas podem ficar no alto. Na diagonal ficam √2 maiores, como as retas. O muro e o parafuso são `Sided`, então F inverte o lado. Ficam no grupo "MURO, PARAFUSO E FECHADA" da paleta. A meia curva em C fica nos grupos de curvas.

### 99.1 Meia curva em C

É a família da curva em C (`PieceDef.IsC`, `PieceCatalog.Family`), com 90° no lugar de 180°: raio n·0,5, com a saída n/2 célula para a frente e n/2 para o lado (a ponta cai na grade). Tem a aderência da C (`HairpinGrip`, e × `BankGrip` na inclinada) e a frenagem de C da IA (`pin`). `IsHairpin` agora quer dizer `IsC`. O seletor "Tamanho", o `raio` no JSON e o `:r` na identidade valem para as duas.

Na de 1 fileira (raio 0,5), a peça de antes e a de depois ficam a 0,7 célula na quina. O `Analyze` não conta essa sobreposição (`TightCorner`).

### 99.2 e 99.3 Torção: muro de parede e parafuso

Na planta são retas. A pista gira em volta do próprio eixo com `PieceDef.RollAt(u)` (graus, com smoothstep nas emendas):

- **Muro:** de 0 a 90° nas primeiras `MuroIn` = 2,5 células, em pé na 1 do meio e de volta nas 2,5 últimas, com smootherstep (`6p⁵ − 15p⁴ + 10p³`, sem tranco na curvatura: a emenda com a peça plana fica suave; antes, 2 células e smoothstep). Teste (`PecasTeste.Limite("muro")`): menor velocidade que passa 5,0 células/s no padrão (leve 6,5, pesado 4,0, macio 5,0); IA 100 sai 0,05 vez por volta. Gira em volta da borda que fica embaixo e desliza meia célula, para ficar em pé no meio da fileira (trilhos a 0,25 e 0,75 de altura, na pista de 2).
- **Parafuso:** plano `ScrewFlat` = 1 célula em cada ponta e uma volta inteira (360°) nas 6 do meio, em volta do eixo meia célula acima da pista. De cabeça para baixo, a pista fica a 1 célula de altura. O eixo sobe ao longo da peça para a borda não entrar na mesa (seção 100.2).
- **Ângulo do muro (99.2b):** o muro deita 30°, 45°, 60° ou 90° (`PieceCatalog.MuroAngles`), escolhido no painel da peça selecionada (botões "Ângulo", `TrackBuilder.SetMuroAngle`). Fica em `TrackPiece.ang` (0 = 90, o padrão; `MuroDeg`), no JSON como `"angulo"` (só abaixo de 90) e na identidade como `:a<graus>` (o de 90° tem a identidade de antes; oval e 8 conferidos: `a34f4cb9` e `81546106`). `RollAt`/`TwistPoint` recebem o ângulo; a física (`TwistFall`) já usa o rolamento, então o muro baixo é mais fácil. Muros seguidos para o mesmo lado formam uma curva só (veja abaixo). O Q não muda (na planta é reta). Teste (`PecasTeste.Limite("muro", 1, 2, ang)`, menor velocidade que passa, padrão · leve · pesado · macio): 30° 2,0 · 2,0 · 2,0 · 2,0; 45° 2,0 · 3,5 · 2,0 · 2,0; 60° 4,0 · 5,0 · 4,0 · 4,0; 90° 5,0 · 6,5 · 4,0 · 5,0. JSON ida e volta e Q fecham nos quatro.
- **Muros seguidos:** muro depois de muro para o mesmo lado vira uma curva só. `Segment.wallIn`/`wallOut` (em `TrackLayout.ComputeBanking`) guardam o ângulo do muro vizinho (−1 se a vizinha é peça comum ou muro para o lado oposto), e `RollAt(u, jIn, jOut, ang)` liga o meio de uma peça ao meio da outra com um smootherstep de 6 células: cada muro tem o seu ângulo no meio, a emenda fica na média e não há trecho parado nela (antes, cada muro voltava ao próprio ângulo e parava na emenda, e a sequência ficava ondulada, vista de trás). Na ponta solta, a rampa de `MuroIn` de antes. Teste (rolamento em t = 0 · 0,1 · ¼ · ½ · ¾ · 0,9 · 1), muros 90° · 30° · 90° · 90°: 0 8 61 90 84 71 60 | 60 49 36 30 36 49 60 | 60 71 84 90 90 90 90 | 90 90 90 90 61 8 0.

`PieceDef.TwistPoint(dir, t, o, dy)` dá a lateral na planta, a altura e o rolamento com sinal (dir +1: o lado direito sobe). A malha (`TrackPieceView.Point`, fatias de 0,1 célula) e o caminho do trilho (`LanePath`, ponto do tipo 4, `LanePoint.twist`/`roll`) usam a mesma conta. O rolamento vira o `bank` do carrinho, que deita junto. A inclinação da curva vizinha não entra na peça (`NoSpill`). Na sobreposição, a peça conta também 1 nível acima, porque a ponte logo em cima bate nela.

**Física** (`RaceSim.TwistFall`): na reta não há curva segurando o carro, só o ímã.

- **De lado:** a derrapagem enche `WallSlip` (9) × sen²(rolamento) × (1 − v/`TwistSafe` (10 c/s)) × `Slip` ÷ `Grip` por segundo. Ela esvazia como sempre (3/s), então quem passa rápido não enche.
- **Abaixo de `WallMinV` (4 c/s):** com mais de 45° de rolamento, o carro cai na hora.
- **De cabeça para baixo** (cos < 0): só segura acima de `ScrewMinV` (6 c/s) × √(−cos).

Velocidades em células/s; no mundo, × `Speed`. Quem cai volta antes da peça, como no loop. Na troca de trilho, quem parar dentro da peça também volta.

Velocidade constante mínima que passa (`PecasTeste.Limite`), igual nas pistas de 2, 4 e 8:

| | padrão | chassi leve | chassi pesado | pneu macio |
|---|---|---|---|---|
| muro | 5,5 | 6,5 | 4,0 | 5,0 |
| parafuso | 6,0 | 6,0 | 6,0 | 6,0 |

**IA:** dentro da peça e até `TwistAiLead` = 1,5 célula antes dela, não deixa a velocidade cair abaixo de `TwistAi` (8,5 c/s). O piloto ótimo do `SetupCalib` passa pela peça acelerando na sonda de frenagem.

### 99.4 Fechada

Cada par de trilhos vizinhos (1 e 2, 3 e 4…) vai para o meio do par em `FunnelIn` = 1,25 célula, fica junto 1,5 célula e abre de novo. Na pista de 2, os dois trilhos viram um só (`PieceDef.FunnelOffset`, usado por `LaneOffsetAt(o, t, faixas)`). Na malha (`FunnelSurface`), as fendas andam junto, e o u da textura é refeito por trechos para a pintura seguir as fendas. A colisão é a de sempre, então quem vem atrás e encosta raspa e perde velocidade.

**IA:** a fechada conta como o cruzamento no `CrossYield`, só com o vizinho do par. Quem chega depois tira o pé até o outro passar.

Teste (`PecasTeste.Fechadas`: todos os trilhos com IA, batida ligada, 4 provas de 5 voltas), saídas e batidas por volta por carro:

| | IA 50 | IA 100 | IA 180 |
|---|---|---|---|
| 2 faixas | 0 · 0 | 0 · 0 | 0 · 0 |
| 4 faixas | 0 · 0 | 0 · 0 | 0,03 · 0,08 |
| 8 faixas | 0 · 0 | 0 · 0 | 0,02 · 0,03 (sem a fechada: 0,06 · 0,18) |

### 99.5 Fechar sozinho (Q)

- **Retas:** `TrackCloser.MovesOf` decompõe uma reta de qualquer comprimento inteiro em retas de 4, 2 e 1 (o salto de 5 e 6 dá o mesmo de antes; o muro dá 4 + 2; o parafuso, 4 + 4).
- **Meia curva em C:** ganhou os movimentos 15 a 20 (raios 1 a 3, dos dois lados) e o `Mirror` deles. Como a C, a busca só percorre essas peças, não as coloca.

`PecasTeste.Run` monta uma pista com cada peça e fecha com o Q. Todas fecharam sem sobreposição: meia C de raio 1, 2 inclinada e 3, muro depois de reta e depois de C, parafuso depois de reta e depois de curva, fechada, e muro na diagonal. A IA de 20 a 200 não saiu da pista em nenhuma.

### 99.6 Carreira, preço e ícones

| Peça | Grupo (`Progresso.ItemOf`) | Abre na prova | Preço |
|---|---|---|---|
| Fechada | `fechada` | `clube-funil` "Funil do Clube" (Clube, pista `clube-9`) | 150 |
| Meia curva em C | `meia-c` | `regional-cotovelos` "Cotovelos em C" (Regional, `regional-9`) | 25 (inclinada 45) |
| Muro de parede | `muro` | `nacional-parede` "Parede da Morte" (Nacional, desafio de sobrevivência, `nacional-9`) | 300 |
| Parafuso | `parafuso` | `global-parafuso` "Parafuso Mundial" (Global, `global-10`) | 1500 |

A carreira passou de 70 para 74 provas. As provas novas são ramos laterais: abrem depois da prova 2 da região (no Global, depois da `global-6`) e não trancam nenhuma outra. Cada oficina libera as peças novas da sua região e das anteriores.

O `CareerTracks` ganhou os códigos H, h (meia curva em C plana e inclinada), W (muro), S (parafuso) e F (fechada).

IA sozinha (`CareerCalib.Table`), volta média e saídas:

| Pista | Piloto ótimo | IA |
|---|---|---|
| clube-9 | 5,18 | 108: 5,31, 0 saídas |
| regional-9 | 8,61 | 124: 10,43 (a mesma proporção da regional-3, com C) |
| nacional-9 | 7,78 | 150: 7,83 |
| global-10 | 17,52 | 178: 17,75 |

O carro do robô (`AiCar`) conta as peças novas pelo comprimento de verdade, e as antigas como antes.

Os ícones (`icone-`, `icone4-`, `icone6-`, `icone8-` + `meia-curva-c[-inclinada]-lado`, `muro-lado`, `parafuso-lado` e `fechada`) saem do `gen-texturas.js` (`laneAt`, `twistMark`). Para o tema enxergar ícones novos, use **Atualizar materiais e ícones**.

`Editor/PecasVista.cs` desenha uma pista de teste longe da mesa, para capturar a malha: `PecasVista.Show(faixas, yaw, pitch, dist, peças…)` e depois `Clear()`.

### 99.6a Perseguição no muro

Assim como no loop (seção 57), a Perseguição acompanha o muro. O "acima" da câmera gira junto com a pista, em `WallCamK 0.8` do rolamento: num muro de 90°, a câmera fica a 72°, quase ao lado do carrinho, do lado para onde a superfície olha, e o carrinho aparece de frente na parede, não de quina. Só a posição muda; o horizonte continua nivelado e a câmera continua olhando para o mesmo ponto.

- `RaceController` lê `LanePoint.roll` no carrinho e `WallCamLead 1` célula (× escala) à frente, fica com o maior e manda para `TopDownCamera.SetCarWall(k, roll)`. Fora do muro, ou com o carrinho fora do trilho, manda 0.
- Na câmera, `wallRoll` segue esse valor com `WallBlendRate 5`. A normal da pista é `up·cos r − direita·sin r`, e a parte de cima do deslocamento (`ChaseUp`…) passa a ir nessa direção. O loop vem depois e continua mandando quando há um.
- O parafuso fica de fora (`Twist == 1` só), porque de cabeça para baixo a câmera iria para baixo da pista.
- Sinal conferido por `TwistPoint(1, 0.5, ±0.4)`: rolamento +90 põe o lado direito em cima (h 0,9 contra 0,1), e a superfície olha para a esquerda. É para lá que a câmera vai.

### 99.7 Protocolo online 7

Um jogo antigo não abre pista com peça nova (`Peça desconhecida`). Por isso o protocolo subiu de 6 para 7 (`OnlineClient.Protocol`, `PROTOCOL` no `servidor.js`): o servidor Node recusa a versão diferente com "Atualize o jogo", e na Steam o filtro `ver` do lobby só mostra salas da mesma versão. As mensagens não mudaram. Teste: `cd servidor && npm test`, tudo certo.

## 100. Emendas entre peças

### 100.1 Medição

`PecasTeste.Emendas(top)` (`script eval 'return Autorama.PecasTeste.Emendas(40);'`) monta, para cada par de tipos de peça (27 variantes: cada tipo com os dois lados, mais reta e curvas subindo; 729 pares), largada + reta + A + B + reta, e anda pela pista em passos de 0,05 célula medindo a altura das duas bordas como a malha (`SurfaceY`, ou `TwistPoint` no muro e no parafuso). Mede a **quina** (segunda diferença da altura / passo², em 1/célula: a pista muda de inclinação de repente) e o **salto** (mais de 0,05 de desnível num passo, rampa acima de 45°). Devolve os piores, com a peça e o `t`. Referência: emenda comum de curva inclinada com reta ≈ 0,7.

### 100.2 O que a medição achou e o que mudou

- **Meia C inclinada contra muro, parafuso ou inclinada oposta:** degrau de 0,088 na outra ponta (quina 55). A transição de inclinação (`CrossLength 1,5`) era maior que a peça (0,79 célula no centro) e não acabava. Agora `SurfaceY` limita a transição à peça: `min(CrossLength, comprimento)`, ou metade dele quando há transição nas duas pontas (como o `Spill` já fazia). Depois: quina 2,2, sem degrau.
- **Parafuso:** o eixo subia com o rolamento (`max(...)`), o que dobrava a curva (quina 11,8 em t = 0,37). Agora o eixo sobe `ScrewLift 0.23` ao longo da peça, com smoothstep de `ScrewRise 1.3` células a partir do começo do giro, e desce igual no fim. A subida é um pouco à frente do giro, então a borda de baixo nunca entra na mesa (mínimo 0,000). De cabeça para baixo, a pista fica a 1,23 (antes 1,0). Depois: quina 1,7. Física: `Limite("parafuso")` = 6,0 em todos os ajustes. Tentativas com folga presa ao rolamento (`x³/(x² + ε)`) ficavam entre −0,02 e −0,04 na mesa, porque a borda desce em primeira ordem assim que começa a girar.
- **Muro:** ver seção 99.2 (smootherstep, muros seguidos numa curva só). Depois: quina 1,4 na ponta, com rampa subindo do lado.
- **Resto:** abaixo de 1. Os piores agora são a meia C (2,2, espremida pelo tamanho) e o parafuso (1,7).


## 101. Arquibancada com torcida

Grupo **Arquibancadas** na aba COSMÉTICOS (seção 97): quatro enfeites com torcida que reage aos carrinhos. Como todo enfeite, fica fora da identidade da pista e não mexe na corrida; só lê a posição dos carros, então funciona igual offline e online.

| id | filas × colunas | preço | altura (células) |
|---|---|---|---|
| `arquibancada-pequena` | 2 × 8 | 150 | 0,54 |
| `arquibancada-media` | 3 × 16 | 250 | 0,675 |
| `arquibancada-grande` | 4 × 24 | 400 | 0,81 |
| `arquibancada-coberta` | 3 × 16, com telhado | 350 | 0,97 |

**Prefabs** (`Assets/Autorama/Prefabs/Cosmeticos/`): gerados por `Editor/ArquibancadaGen.cs` (menu **Autorama > Gerar arquibancadas**), com degraus de cubos (`Degrau 0.3` de altura, `Fundo 0.45` de profundidade, `Passo 0.34` entre cadeiras), assentos azuis, muro atrás e, na coberta, pilares e telhado vermelho. O gerador também cria ou atualiza os itens no `Catalogo.asset`, com `altura` = altura do modelo × `Escala 0.45`, para o torcedor ficar com ~0,15 célula, perto do tamanho do carrinho (com escala 1, a primeira versão ficou grande demais na mesa). A frente da arquibancada olha para −z local.

**De frente para a pista:** ao pôr ou arrastar, o giro vira a frente para o ponto mais perto da pista (`TrackBuilder.FacingTrack`, 17 pontos por segmento, `rot = atan2(−dx, −dz)`), sem os 45° sorteados e sem variar o tamanho (`esc = 1`). O fantasma do clique também já mostra esse giro, e o R ainda gira à mão. Vale para todo item cujo prefab tem `Torcida` (`Fixo`). Teste: em 8 pontos da mesa, o produto escalar entre a frente e a direção do ponto mais perto da pista deu 1,00 em todos.

**Braço até o fim:** o carro passa rápido, e a empolgação subia e descia antes de o braço chegar em cima. Agora quem viu o carro (alvo > 0,1) guarda o pico por `Segura 1.4` s. A empolgação sobe a 10/s e desce a 1,5/s, e o braço fica todo em cima já com 40% de empolgação (`emp × 2,5`).

**Mesmo tamanho em pista larga:** a `altura` do catálogo vale em células da pista de 2. Nas de 4, 6 e 8, a raiz da mesa tem escala 2, 3 ou 4 e o carrinho não muda, então `CellsPerMeter` divide pela `Scale` (com `Raio` e `OnTrack` agora de instância). Assim o enfeite tem o mesmo tamanho no mundo, ao lado do carro, em qualquer largura. Isso vale para todos os enfeites, árvores e pedras inclusive, que antes ficavam 2 a 4 vezes maiores nas pistas largas.

**Torcida** (`View/Torcida.cs`, `[ExecuteAlways]`, no prefab): um torcedor por cadeira (12% vazias, sorteio fixo por filas × colunas). Corpo de cápsula na cor da camisa (6 cores), cabeça e braços cor de pele. São desenhados com `Graphics.RenderMeshInstanced`, um lote por material, sem GameObject por pessoa.

Reação, por torcedor:
- **Parado:** balança de leve, cada um no seu ritmo e fase.
- **Carro perto** (até `Alcance 3` unidades no plano): a empolgação vai a `(1 − d/Alcance) × (0,35 + 0,65·v/VRef)`, com `VRef 6`. Sobe rápido (4/s) e desce devagar (1,2/s), por isso a onda segue o carro pela arquibancada. Com empolgação, o torcedor pula (até 0,12) e ergue os braços.
- **"Ohhh":** um carro perto que vinha acima de metade da `VRef` e perdeu mais da metade da velocidade em 0,15 s (`Queda 0.5`), por exemplo ao sair da pista. Os torcedores a menos de 0,8 × `Alcance` põem as mãos na cabeça e inclinam para trás por `OhTempo 1.6` s.

Os carros vêm de `CarView.Todos` (lista estática, preenchida no `OnEnable`/`OnDisable` do `CarView`). `FindObjectsByType` não acha objetos com `HideFlags.DontSave`, que é o caso dos enfeites e carros da mesa. A velocidade é medida no espaço local da arquibancada.

Ainda não tem: som de torcida (falta o áudio) e camisas nas cores dos pilotos.

**Teste:** arquibancada média no meio da borda da mesa, com um carro passando de −2,5 a 0,3 na frente (40 passos de 16 ms) e `Update` chamado direto. Na captura, a torcida perto do carro aparece com os braços erguidos e a do lado oposto em repouso. Traduções: 5 textos nos 5 idiomas (`idiomas.js`: faltam 0).

### 101.1 Arquibancada esticada ao longo da pista

A arquibancada não é mais um bloco solto: é um trecho que acompanha a pista, nas retas e nas curvas, dos dois lados.

- **Pôr:** o clique acha o ponto mais perto no caminho da pista e o lado dele (`Perto`). Nasce com as cadeiras do prefab (8, 16 ou 24), centrada ali. A prévia no mouse já mostra o trecho.
- **Esticar:** com a arquibancada selecionada, aparecem dois pegadores (esferas da cor da seleção, `0,3/Scale` célula) nas pontas. Ao arrastar, a ponta vai até o ponto da pista mais perto do mouse, procurado só a até 3 células da ponta atual, para não pular para outro trecho. O mínimo é de `ArqMinCol 4` cadeiras. Em circuito fechado, o trecho passa pela largada.
- **Arrastar o corpo:** escorrega ao longo da pista (janela de 4 células) e troca de lado se o mouse passar para o outro. **R** passa para o outro lado. Del tira.
- **Distância:** a frente fica a `ArqDist 0.8` célula do centro da pista (com 0,7, encostava por fora da curva na pista de 8).
- **Caminho** (`TrackBuilder.Arquibancada.cs`, `Caminho`): 25 pontos por segmento (`PoseAt`), com o comprimento acumulado `u` e a direção. A linha da frente usa um ponto a cada `ArqPasso 0.2` célula: `ponto(u) + esquerda(direção) × lado × ArqDist`.
- **Malha:** o perfil dos degraus (espelho, piso, faixa do assento, muro de trás e, na coberta, o telhado e os pilares a cada ~6 cadeiras) é puxado ao longo da linha, com tampas nas pontas e 3 submalhas (concreto, assento, telhado, com os materiais do prefab achados pelo nome). As medidas são as do prefab × `Torcida.Escala / Scale`. A malha só é refeita quando a linha muda (`ArqChave`, um hash dos pontos). O MeshCollider serve para o clique.
- **Torcida:** em cada fila, uma cadeira a cada `Passo` ao longo da linha daquela fila, centradas, e cada torcedor virado para a pista (`Torcida.Assentos`, com giro e escala por torcedor). Na curva, a fila de fora tem mais gente.
- **Dados:** o `Enfeite` ganhou `linha` (pontos da frente, em células), `u0`, `comp`, `lado` e `colunas`. No JSON (`EnfeiteSave`) eles vão como `linha` (x, y alternados, y para baixo), `u0`, `comp`, `lado` e `colunas`. A linha fica gravada, então mexer na pista não move a arquibancada; se a pista passar por cima (`ArqNaPista`: frente e fundo a menos de 0,62 célula), ela sai, como os outros enfeites. Arquibancadas antigas, sem `linha`, continuam como bloco.
- **Preço:** `EnfeiteCatalog.Preco` cobra o preço do catálogo a cada "colunas" do prefab (a média, 250 a cada 16 cadeiras).
- **Teste** (pista de 8, escala 4): a média pôs 16 cadeiras (0,61 célula, 250). Esticada 3 células, ficou com 94 cadeiras e preço 1469. A grande foi posta dos dois lados de uma curva e esticada em 20 passos: as duas seguem a curva, e a captura mostra degraus, telhado e torcida.


### 101.2 Pôr e esticar no mesmo clique

Com a arquibancada armada na paleta, o clique põe e, se o botão continuar apertado, o mesmo arrasto já estica. O ponto do clique vira uma ponta (âncora, `arqAncora`) e o mouse puxa a outra, para qualquer lado da pista (`TrackBuilder.EsticarNova`; o ponto do mouse é procurado a até 3 células do último, `arqUlt`). Com menos de `ArqMinCol` cadeiras de arrasto, fica o mínimo para o lado do mouse. Um clique sem arrastar deixa o tamanho do prefab, centrado no clique.

Depois de pôr, a arquibancada sai da paleta (desarma) e fica selecionada com os pegadores, prontos para ajustar. `PlaceArmed` guarda o índice em `NovaIndex`, e o `BuilderInput` marca o arrasto com `pressedHandle = 2`. O desfazer tem dois passos: pôr e esticar.

Teste (pista de 8): a média nasceu com 0,61 célula. Com o mouse 2 células à frente, ficou com 2,00. Voltando até 2 células atrás da âncora, ficou com 1,65, porque ali o `Why` barrou um trecho (a mesa ou outra parte da pista).

### 101.3 Mesa que cresce e troca de largura

- **Mesa que cresce para a esquerda ou para cima** (`TrackBuilder.Grow`, deslocamento `dx, dz`): a `linha` da arquibancada anda junto com o `pos`. Antes só o `pos` andava, e a arquibancada ficava para trás, longe da pista.
- **Troca de 2, 4, 6 ou 8 carros** (`AdaptTo`): a `ArqChave` inclui `Faixas`, então a malha é refeita na escala nova. As `colunas` (e o preço) são recontadas pelo `comp` em células. A linha continua no mesmo trecho da pista, e os degraus e a torcida ficam do mesmo tamanho ao lado do carro.
- **Teste:** a média, posta numa pista de 2 (16 cadeiras, 0,68 de altura no mundo), foi para 8 carros. Ficou na mesma linha, com 0,68 de altura e 64 cadeiras, porque o mesmo trecho em células é 4 vezes mais longo no mundo.
- **Afundava na mesa ao trocar a largura:** a altura do objeto da arquibancada (`GroundY = −Thickness/Scale`, o tampo no espaço da raiz) só era posta quando ele nascia. Ao passar de 2 para 6 ou 8 carros, a raiz cresce 3 ou 4 vezes e o −0,09 antigo virava −0,27 ou −0,36 no mundo, enterrando os degraus. Agora `MontarArquibancada` põe a altura de novo a cada vez. Teste: posta com 2 e passada por 4, 6, 8 e 2, a malha ficou sempre entre −0,090 (o tampo) e 0,585 no mundo.

### 101.4 Destaque do enfeite selecionado

O enfeite selecionado ganha o mesmo destaque amarelo das peças de pista (`TrackPieceView.SetHighlight`), em vez do disco que ficava embaixo dele. `TrackBuilder.Destacar` põe em cada `MeshFilter` do enfeite um filho "Destaque" com a mesma malha e `theme.selected` em todas as submalhas. Nos enfeites do pacote, a cópia é 4% maior (o pivô fica na base). Na arquibancada, a cópia é inflada pelas normais (`0,004/Scale` célula por face). Antes ela só subia 0,006, e as faces de lado brigavam com a malha de baixo e apareciam listras. Os pegadores continuam nas pontas. O destaque some na corrida. Teste: com a arquibancada selecionada, 1 destaque nela e 0 na árvore; com a árvore selecionada, 0 na arquibancada e 2 na árvore (duas malhas). Na captura, o pinheiro aparece todo amarelo.

### 101.5 Pegador em forma de seta

Os pegadores das pontas são uma seta dupla amarela (⟷), grossa (0,12) e com brilho, deitada ao longo da pista e solta logo além da ponta, a 0,75 do tamanho dela. A malha é gerada uma vez (`SetaMesh`, contorno de 10 pontos extrudado) e o material também (`SetaMat`, URP Lit com emissão). O tamanho é `0,5/Scale` célula, e a seta pulsa ±8% no Play (`LateUpdate`). O `BoxCollider` (0,7 × 0,5 × 1,2) é maior que a seta, para o clique pegar com folga.


## 102. Tutorial da primeira vez

Na primeira abertura, por cima do menu inicial, aparece "Primeira vez aqui?" (**Começar o tutorial** · **Pular**). O tutorial tem duas fases: montar uma pista e correr nela. O código fica em `Race/RaceController.Tutorial.cs`, com ganchos em `RaceController.cs` (`BuildTutorialUI` no `Start`, `TutTick` no `Update`, Enter e `sim.Step` travados, botão **Refazer tutorial** em Opções) e em `BuilderPanel` (`TrackSaved`, `HighlightTiles`, `HighlightClose`, classe `tut-hi`).

### 102.1 Quando aparece

`PlayerProfile.tutorial` (`perfil.json`): 0 nunca fez, 1 terminou a construção (falta a corrida), 2 terminou e 3 pulou ou saiu no meio. Ele pergunta com 0 e, com 1, oferece "Continuar o tutorial?", que reabre a pista guardada em `tutPista`. Quem já tem pista salva ou `carreira-1.json` (`TutVeteran`) passa direto para 3 e não vê a pergunta. **Sair do tutorial** e **Pular** também gravam 3. Opções → **Refazer tutorial** volta a 0 e começa.

### 102.2 Construção

O tutorial usa as travas do construtor da carreira (seção 72). Só valem reta curta, reta comprida, curva longa e meia curva, sem rampa (`TutPiece`, e `TrackCloser.Allowed = TutId` para o Q). A mesa tem 35 células (`TutMesa`), `SaveGate = null` (de graça) e a pista começa nova, com a largada. Os passos são cartões embaixo da mesa (`.tut-card`), cada um com texto, condição e um `hold` opcional, que espera **Continuar** ou Enter:

1. Boas-vindas.
2. Mover a mesa: 0,6 s arrastando com o botão direito ou o do meio (`tutPanT`, pelo `Mouse.current`).
3. Aproximar: 3 quadros de roda para a frente (`tutZoomIn`).
4. Afastar: 3 quadros de roda para trás, com a dica do C (`tutZoomOut`).
5. Vista 3D: V ou o botão 3D (destacado, `Highlight3D`), e depois 0,6 s girando com o botão direito. O `tick` do passo zera o arrasto enquanto `cam.Tilted` é falso.
6. De volta para cima: V de novo (`!cam.Tilted`).
7. A largada.
8. Reta (os cartões de retas ficam destacados).
9. Curva (com a dica do F).
10. Outra reta.
11. Desfazer: Ctrl+Z ou o botão (`HighlightUndo`; passa com `builder.CanRedo`).
12. Refazer: Ctrl+Y ou o botão (`HighlightRedo`; passa com `!builder.CanRedo`).
13. Apagar: clicar numa peça e Delete, ou o botão da lixeira (`HighlightRemove`, mesa liberada), ou Backspace para a última. Passa quando o número de peças diminui. Ao sair do passo, a seleção é desfeita, para as peças seguintes encaixarem na ponta.
14. Mais 3 peças livres.
15. Q (botão Fechar circuito destacado; pulado se a pista já fechou).
16. O custo (`PiecePrice.Total`) e salvar (o evento `TrackSaved`).

Ao salvar, a pista fica paga na Carteira (`Carteira.Dar`), e mexer nela depois só cobra o que passar disso. As travas voltam por `OnProfileChanged`.

**O Q a cada peça.** Depois de cada mudança, o tutorial começa um `TrackCloser.Start` próprio e bombeia 4 ms por quadro. Ele não bombeia enquanto o Q do jogador roda, porque os dois dividem o `searchOk`. Se o resultado for "não fecha", o cartão mostra o aviso para desfazer. Medido por `script eval`: um caso que fecha leva 16 a 31 ms e um que não fecha, 3 a 7 s. Por isso o teste roda em segundo plano, e não de uma vez.

### 102.3 Corrida

Os ajustes da corrida (`set`) vão para o PlayerPrefs `autorama.tutorial.corrida` e voltam no fim, ao sair ou na próxima abertura, se o jogo fechou no meio. Só a câmera escolhida fica. Durante o tutorial valem: pista do construtor, 1 carro (gente, carro padrão), turbo ligado, sem fantasma, sem corrida por tempo e 99 voltas. Os passos usam as teclas do jogador 1, lidas do `Controles`:

1. Apresentação.
2. Câmeras 1, 2, 3 e 4 (`set.cameraMode`).
3. Escolher a câmera e Enter, que larga.
4. Segurar Acelerar (passa com v > 50% da final).
5. Acelerador no fundo até sair na curva (`offs`) ou completar uma volta.
6. "Saiu da pista!" e Recolocar (pulado se não saiu).
7. Meia aceleração: uma volta sem sair (`laps` e `offs`).
8. Ajuste fino: Meia − e Meia + mudam o `HalfOf(0)`, mais uma volta limpa.
9. Turbo: o tanque é enchido e o passo pede 0,5 s de turbo.
10. 3 voltas: `set.laps = 3` e uma largada nova, até `Done`.
11. Parabéns. Os ajustes voltam e o menu inicial abre.

Num passo `hold`, a física para (`TutHold` no `Update`) e o som dos carros também, como na pausa (`AudioTick`).

### 102.4 Teste

Feito no Play, com os dados do jogador em backup e restaurados depois, chamando os métodos por reflexão e o `sim.Step` à mão:

- **Construção.** Todos os passos passaram. A reta curtinha foi recusada. O Q fechou com 11 peças. O custo mostrado foi ◎ 255, e a pista ficou paga em 255.
- **Corrida.** Com a final de 17, o carro no fundo saiu na primeira curva longa, e o recolocar seguiu. A volta a 60% foi limpa, e a 65% também. As 3 voltas terminaram em `Done`.
- **Ajustes no fim.** Voltaram (8 carros, 3 voltas), ficou só a câmera escolhida e o backup foi apagado.

### 102.5 Só o foco recebe clique, e o foco pulsa

Durante o tutorial, um clique fora do que o passo pede é engolido.

- **Na interface:** `BuilderPanel.ClickGate`, um `PointerDownEvent` com `TrickleDown` na raiz, chama `StopImmediatePropagation` quando o elemento clicado não está dentro de `.tut-card`, `.tut-ask`, `.tut-hi` ou `.pal-tab` (as abas da paleta ficam sempre livres). O cartão fica no alto, no meio (`top: 84px`), longe da paleta, que fica embaixo.
- **Na mesa:** `BuilderPanel.WorldGate`, checado no começo do `BuilderInput.HandleMouse`, vale só para o botão esquerdo.
- **Câmera:** o botão direito, o do meio e a roda continuam livres.

Por passo:

| Passo | O que aceita clique (além do cartão) |
|---|---|
| Curva | a mesa (`world`), para selecionar e apertar F |
| Ctrl+Z | Desfazer, na barra e no painel (`HighlightUndo`) |
| Peças livres | qualquer cartão aberto da paleta (`tiles`) e a mesa |
| Q | o botão Fechar circuito (`HighlightClose`) |
| Salvar | o bloco de salvar, com o nome e o botão (`HighlightSave`) |
| Corrida | só o cartão |

O destaque pulsa. A raiz alterna `tut-pulse` a cada 450 ms, e `.tut-pulse .tut-hi` vai para borda branca, fundo mais forte e escala 1,05, com transição de 0,4 s. Os portões voltam a `null` no `TutClose`.

**Teste** (`TutClickOk` por `script eval`):
- botão dentro do cartão: aceita;
- texto dentro do destaque: aceita;
- cartão da paleta sem destaque: recusa, e aceita com `tiles`;
- outro botão: recusa.

## 103. Pilotos com nome nas provas comuns da carreira e os pilotos do Global

Antes, nas provas comuns da carreira (corrida, desafio, construtor, eliminação), só o jogador ("VOCÊ") e o rival tinham nome. Os outros carros apareciam como **"ROBÔ · TRILHO N"** no painel, na etiqueta (F1) e na narração. Agora cada carro tem o nome e a cor de um piloto da região.

- **`RegionDef.pilotos`** (`"pilotos"` em cada região do `carreira.json`): nome e cor de quem corre nas provas comuns. O carro e o jeito de pilotar continuam pela regra de antes (carro pela pista, jeito revezado por `StyleOf`, níveis da região), para não mudar a dificuldade.
- **`Career.Grid(região, nó, ais, grid)`**: embaralha os pilotos da região com a semente do nó (`SeedOf(n.id, 0)`), tira o rival da prova e põe um em cada carro de 1 a `ais`; num nó rival, a partir do carro 2. É a mesma prova, então são os mesmos pilotos nos mesmos carros.
- `RaceController.Career`: `kGrid` é preenchido ao largar. `CareerName` e `CareerColor` usam o `kGrid` quando a prova não é campeonato nem o carro do rival. A eliminação avisa "Marina Faísca eliminado · sobram 3".
- Fora da carreira (corrida livre, campeonato offline) o "ROBÔ · TRILHO N" continua, porque ali o jogador escolhe o robô.

| Região | Pilotos das provas comuns |
|---|---|
| Garagem | Zé da Oficina, Lu Parafuso, Bia Roda (nova) |
| Clube | Rafa Turbo, Nina Pistão, Marina Faísca, Zé da Oficina, Lu Parafuso |
| Regional | Marina, Rafa, Nina, Dona Célia, Tio Beto, Lu, Zé |
| Nacional | Marina, Rafa, Nina, Dona Célia, Tio Beto, Dr. Curva, Zé, Lu |
| Global | SquadFun, Bilboque, Kojiro, Leector, Devair, Nebrown, Peripato, Sofia Lindqvist, Mateo Ruiz, Aiko Tanabe |

Nenhuma região tem menos pilotos que o maior número de adversários das provas dela. O Felix Badar, o Ianzin e o Rios não entram nas provas comuns: só nos campeonatos do Global e, o Felix, como rival.

### Pilotos do Global

Nove pilotos novos que só aparecem na região Global: **Ianzin**, **Rios**, SquadFun, Bilboque, Kojiro, Leector, Devair, Nebrown e Peripato. Eles entraram no lugar de Lukas Brandt, Chloé Marchand, O Campeão e Dr. Curva nos campeonatos do Global; O Campeão e o Dr. Curva continuam nas regiões de antes.

- **Ianzin**: tão bom quanto o Felix: IA 200 e garagem nível 11 (`"nivel": 11`), Fórmula com turbo eficiente, jeito constante.
- **Rios**: o segundo melhor: IA 196–198 e nível 10, motor longo, asa, macio e turbo explosivo, jeito agressivo.
- Os outros: IA 174–190, cada um com carro, cor e jeito próprios.

| Campeonato | Pilotos (IA) |
|---|---|
| Copa Global | Aiko 184, Sofia 182, Mateo 180, SquadFun 178, Bilboque 176, Peripato 176, Nebrown 174 |
| Lendas (convite) | Felix 200 (n11), Ianzin 200 (n11), Rios 198 (n10), Aiko 194, Kojiro 190, Leector 188, Devair 186 |
| Mundial | Felix 200 (n11), Ianzin 200 (n11), Rios 196 (n10), Kojiro 186, SquadFun 184, Leector 182, Peripato 180 |

Cada campeonato tem 7 pilotos mais o jogador, o mesmo que antes (`Champ.MaxPilots = 8`). Os nomes estão nas 5 tabelas de idioma, iguais em todas.

**Teste** (`script eval`, `Career.Grid` em todas as provas comuns): nenhum carro sem piloto. `garagem-1`: Zé da Oficina; `clube-1`: Lu Parafuso, Marina Faísca; `nacional-1`: Rafa Turbo, Zé da Oficina, Dr. Curva, Lu Parafuso, Tio Beto; `global-1`: Peripato, Aiko, Sofia, Mateo, Nebrown, Bilboque, Kojiro; nos rivais o carro 1 fica com o rival. Os três campeonatos do Global leem 7 pilotos, com o Ianzin em IA 200 e nível 11.

## 104. Objetos do enredo e controles travados na carreira

Primeira etapa do enredo "A caixa do Tio Fê" (`docs/enredo.md`, fase H do `docs/carreira.html`). Os controles da corrida chegam aos poucos, cada um como um objeto que alguém entrega. **Só na carreira:** corrida livre, campeonato, online e tutorial continuam com tudo.

**`Career.Itens`** (`Career/CareerData.cs`): cada objeto vem de um nó quando ele chega às estrelas pedidas (2 = campeão). Não há campo novo no save: o objeto é lido das estrelas do nó (`Career.Has(save, id)`), então um save antigo já tem o que ganhou. Com o "Desbloquear tudo" (`Progresso.All`), tudo vale.

| Id | Objeto | Nó (estrelas) | Abre na carreira |
|---|---|---|---|
| `gatilho-duplo` (`ItemMeia`) | Gatilho de dois estágios | `garagem-oficina` (1) | meia aceleração |
| `lata-nitro` (`ItemTurbo`) | Lata de nitro do Fê | `garagem-8` (1) | turbo |
| `caixa-grande` | Caixa grande do Fê | `garagem-9` (1) | (história) |
| `controle-celia` (`ItemFino`) | Controle da Dona Célia | `clube-taca` (2) | ajuste fino da meia |
| `caderno-curva` | Caderno do Dr. Curva | `regional-drcurva` (1) | (história; parciais e fantasma ficam para depois) |
| `foto-96` | Foto de 1996 | `nacional-campeao` (1) | (história) |
| `carro-fe` | Carro do Fê | `global-mundial` (2) | bolha Fórmula (já abria ali, seção 93) |

**As travas** (`RaceController.Locked(k, item)`: carro 0, numa prova da carreira, sem o objeto):
- **Sem `gatilho-duplo`:** a tecla Meia não faz nada, o marcador da meia some do painel e o rótulo fica "ACELERAR A". O gatilho analógico do controle continua analógico.
- **Sem `controle-celia`:** meia − e meia +, o direcional do controle e arrastar o marcador não fazem nada; a meia fica no valor do ajuste "Meia aceleração" (`set.halfGas`), e o ▲ aparece sem as teclas do lado.
- **Sem `lata-nitro`:** a prova corre sem turbo para todos, IA inclusive (`NodeSettings` e a largada da prova: `turbo = turboLivre || n.turbo && Has(ItemTurbo)`), para ninguém ter turbo que o jogador não tem. O "Turbo sem fim" (`turboLivre`) dá turbo a todos mesmo assim: é a prova que entrega a lata. O cartão avisa "Sem turbo: você ainda não tem a lata de nitro."

**A estrela "Sem usar o turbo" sem a lata.** Numa prova que corre sem turbo porque falta a lata (`Career.SemLata`), essa estrela sairia de graça. Então ela vira **"Sem sair da pista"** (`Career.Meta(save, nó, i)` devolve um `semSair 0` no lugar do `semTurbo`). Vale no cartão, nos objetivos ao vivo, no resultado e na conta das estrelas (`Avaliar(n, r, save)`, que o `Record` também usa). Com a lata, volta a ser "Sem usar o turbo". O "Turbo sem fim" (`turboLivre`) não muda. São 9 provas com essa estrela; na prática, `garagem-3` e `garagem-7` (dá para chegar no Clube sem a `garagem-8`, pela `garagem-7`). Teste (`script eval`, `garagem-3`): sem lata, vencer sem sair = 3★ e vencer saindo 2 vezes = 2★; com a lata, as duas = 3★. `regional-mirante` (`turboLivre`) continua "Sem usar o turbo".

**Na tela:**
- Cartão do nó: "Entrega: Controle da Dona Célia (ajuste fino da meia aceleração) · sendo campeão", com ✓ quando já tem.
- Resultado: "Ganhou: Gatilho de dois estágios (meia aceleração)", só na vez em que o nó passa das estrelas pedidas (`kItemsNew`).

**Teste** (`script eval`, com `Progresso.P.tudo = false` só na memória e um `CareerSave` novo, sem gravar): save novo → meia, turbo e ajuste fino travados; `garagem-oficina` 1★ → abre a meia; `garagem-8` → abre o turbo; `clube-taca` 1★ → ajuste fino continua travado; `clube-taca` 2★ → abre. `ItemsOf("clube-taca", 1)` não entrega nada; com 2, entrega o controle. Compilado sem erro; a trava no Play (teclas na prova) ainda não foi conferida na tela.


## 105. IA: salto sem freio e mais saídas de pista

- **Salto:** antes a IA chegava na ponta da rampa a `JumpAi × m` (freava se vinha mais rápido). Mas na velocidade máxima o carro voa e pousa no trilho, então agora a rampa não pede freio: `JumpAi` (por vão) virou a velocidade **mínima** na ponta (`jumpMin`, `need = max(need, jumpMin)`). As curvas antes e depois do salto ainda freiam (`needCurve`), e o gatilho continua dosado com o salto à vista.
- **Erro de propósito:** m entre `AiMissLo 1,45` e `AiMissHi 1,6` (era 1,3–1,4) e dura `AiMissTime 3` s (era o sorteio de 1,2 s, que acabava no meio da curva). Chance por sorteio, `AiMiss`: 0,02 + 0,16·(1 − q)^1,5 até a 100 (18% na 1, 2% na 100; era 12,5% e 0,5%); de 101 a 200 cai de 2% a 0,8%. O jeito (agressivo ×2, constante ×0,3, nervoso pressionado ×6) continua.
- **Por quê:** com 1,3–1,4 por 1,2 s a derrapagem não passava de 0,46: em 12 provas de 5 voltas na `clube-2`, qualidade 30, foram 14 erros e **nenhuma** saída.

**Teste** (`CareerCalib.Table`, 12 provas de 5 voltas, IA sozinha), saídas por prova antes → depois:

| Pista | IA | Saídas | Volta média |
|---|---|---|---|
| clube-2 | 30 · 70 · 100 | 0 → 1,5 · 0 → 0,6 · 0 → 0,3 | 4,85→4,77 · 4,73 · 4,31→4,30 |
| global-1 (salto) | 70 · 100 · 130 · 180 | 0 → 0 | 14,79→14,07 · 13,89→13,30 · 13,47→12,96 · 12,47 |

Na global-1 as curvas são inclinadas e longas: mesmo a 1,6 × o limite o carro bate na velocidade máxima antes, e não sai. Os tempos do relógio da carreira (seção 70) vieram da IA de antes; nas pistas com salto a IA ficou ~4% mais rápida.

## 106. Cenas do enredo na carreira

Segunda etapa do enredo "A caixa do Tio Fê" (`docs/enredo.md`): a história aparece na tela em quadrinho, por cima da carreira.

**Dados:** `Resources/Carreira/cenas.json`, fora do `carreira.json`.
- `elenco`: nome e cor de quem fala. A cor pinta o retrato e o nome.
- `cenas`: `id`, `quando`, `no`, `estrelas` (padrão 1) e `falas` (`quem`, `texto`; `quem` vazio = narração, em itálico e sem retrato).
- `quando`:
  - `regiao`: `no` é o id da região; aparece quando o mapa dela abre e a região ainda não tem estrelas.
  - `antes`: `no` é o id do nó; aparece ao correr o nó pela 1ª vez (sem estrelas). No fim, a prova larga sozinha.
  - `depois`: aparece no resultado, quando o nó passa das `estrelas` pedidas nesta prova (`before < estrelas <= after`).
  - `derrota`: aparece no resultado quando a prova não deu estrela e o nó continua sem nenhuma (`after == 0`). Usada nos rivais: a provocação do rival e um conselho de quem está por perto.
- `Career/Cenas.cs`: carrega e traduz (`L.T` em cada `texto`; o `quem` fica em português, é a chave da cor, e é traduzido na tela), `De(quando, no)`, `Cor`, `Iniciais` ("Dona Célia" → DC, "Ianzin" → IA).

**Tela** (`Race/RaceController.Cenas.cs`, classes `.k-cena*` no `Construtor.uss`): fundo escurecido, caixa embaixo (acima dos painéis dos pilotos), retrato redondo com as iniciais na cor do personagem, nome, fala e a dica "Enter ou clique continua · Esc pula". Enter, Espaço ou clique avançam; Esc pula a cena (as outras teclas da carreira ficam paradas enquanto ela está aberta).

**Uma vez por save:** `CareerSave.vistas` guarda os ids das cenas vistas (pular também conta). Save antigo: as cenas de região e de "antes" só aparecem se a região ou o nó ainda não tem estrelas, e as de "depois" só na hora em que as estrelas chegam; quem já passou de uma parte não vê a cena dela.

**Cuidado:** `PlayCenas` salva o save por último. Salvar chama o `Progresso.Refresh`, que redesenha o mapa e pergunta de novo pelas cenas; se salvar antes de mostrar, a segunda chamada apagava as falas (a lista nova é montada à parte e `PlayCenas` não faz nada com uma cena já aberta).

**Cenas da 1ª leva (23, 57 falas):** chegada em cada região (5), Zé antes da 1ª prova, o gatilho, a lata de nitro, o Tio Beto antes e depois, a ida para o Clube, a Dona Célia (antes da 1ª prova do Clube e o controle na Taça), Marina, Dr. Curva e o caderno, a foto riscada, O Campeão e a foto de 96, o convite, o Felix antes e depois da série, o carro do Fê e o epílogo. Texto completo e ordem em `docs/enredo.md`. Duas falas do Felix são as `rivalFrase`/`rivalVitoria` dele, com a tradução que já existia.

**Idiomas:** as 57 falas e a dica estão nas 5 tabelas. O `ferramentas/idiomas.js` passou a ler o `cenas.json` (`texto` e `quem`).

**Mais falas (106.1):** 38 cenas novas, 76 falas. Total: 61 cenas, 133 falas.
- Peça ou regra nova, na 1ª vez: relógio (`garagem-2`), chuva (`garagem-4`, `clube-chuva`, `regional-chuva`, `nacional-serra`, `global-chuva`), largada atrasada (`garagem-7`, `global-perseg`), campeonato (`garagem-copinha`), viaduto, funil, eliminação (`clube-elim`, `global-elim`), curva em C, salto, resistência (3), loop, parede, parafuso.
- Pistas do Fê no meio das regiões: a bancada do relógio, o castigo do Beto, a Dona Célia depois da `clube-copa`, o adesivo "F.B., 1994" no `regional-mirante`, a notícia do GP que o Beto recorta.
- Depois dos campeonatos: `garagem-rei`, `clube-copa`, `regional-copa`, `nacional-gp`, `global-copa`.
- Derrota (5): Tio Beto, Marina, Dr. Curva, O Campeão e Felix.
- Global: uma cena com cada amigo (Kojiro e Leector, Devair, Bilboque e Nebrown, Peripato, SquadFun), as lendas (Sofia e Mateo, Aiko), o Rios antes e depois da Perseguição, o Ianzin antes do Rei do Mundo e depois da Copa, e a largada das Lendas.
- O elenco ganhou Bilboque, Kojiro, Leector, Devair, Nebrown, Peripato, Sofia Lindqvist, Mateo Ruiz e Aiko Tanabe, com a cor do `carreira.json`.
- Teste (`script eval`): 61 cenas, todas num nó que existe e com quem fala no elenco; `CenasDepois` no `garagem-9`: 0→0 dá `g12-beto-perde`, 0→1 dá `g5-caixa-grande`. `idiomas.js`: faltam 0 nas 5 tabelas.

**Teste** (Play, save novo só na memória, com backup e restauração dos dados do jogador): abrir o mapa da Garagem → a chegada (2 narrações e a Lu), `vistas = g0-caixa`; correr `garagem-1` → as 2 falas do Zé e, no fim, a prova larga (`tela = Race`); `garagem-9` com 0→1 estrela → a cena do Tio Beto. Validação do JSON (`script eval`): 23 cenas, todas ligadas a um nó ou região que existe, e todo personagem com cor no elenco. Na captura, a caixa ficava em cima dos painéis dos pilotos; subiu para 170 px do fundo.


## 106. Salto nas pistas largas e a IA chegando nele

**Por que ficava absurdo.** Na pista de 4, 6 e 8 tudo é × `Scale` (2, 3, 4), a velocidade × √`Scale` e a gravidade fica igual (`G = Speed²/Scale = 1`). O voo era o da pista de 2 ampliado `Scale` vezes, inclusive na altura, mas o carrinho não cresce (0,18): na de 8 ele subia 4× mais alto em relação a si mesmo.

**Física** (`RaceSim`): a velocidade vertical da decolagem e a gravidade do voo são divididas por `JumpFlatK = Scale^JumpFlat`, com `JumpFlat = 0,5`. O alcance até voltar à altura da ponta não muda em células (o vão continua pedindo a mesma velocidade: `JumpAi` igual), e a altura acima da ponta cresce com √`Scale` em vez de `Scale`. Com `JumpFlat = 1` a altura ficava igual à da de 2, mas a descida depois da ponta ficava longa demais e o carro passava da rampa de pouso (na `global-c5`, de 8, pousava na curva C e saía).

Altura máxima do voo acima da decolagem, no mundo, IA 100 (`SaltoTeste.Run`), em 2 · 4 · 6 · 8 faixas:

| Pista | Antes | Agora |
|---|---|---|
| global-2 (vão 3) | 3,0 · 6,1 · 9,1 · 12,2 | 3,0 · 4,3 · 5,3 · 6,1 |
| global-1 (vão 2) | 1,6 · 3,4 · 5,1 · 6,9 | 1,7 · 2,4 · 3,0 · 3,4 |

**Rampa achatada junto (106.1).** Só o voo achatado deixava o salto torto: a rampa continuava com a inclinação de antes e o carro saía da ponta com metade do ângulo dela (na de 8), dobrando no ar; no pouso, o mesmo. Agora a rampa também fica ÷ `JumpK` na altura: `TrackMath.JumpFlat 0,5`, `TrackMath.JumpK(faixas) = Scale^JumpFlat`, guardado em `Segment.jumpK` por `TrackLayout.SetFaixas` (chamado no `TrackBuilder.Rebuild` e no `RaceSim.SetTrack`) e usado no `SurfaceY` e na inclinação do caminho. Na física, a ponta é `Lip / JumpFlatK` e a decolagem `v · inclinação` da rampa achatada, tangente a ela. Como a pista inteira do salto e o voo encolhem na vertical pelo mesmo fator, o ponto de pouso é o mesmo da física sem achatar (`JumpAi` vale igual). O tranco do pouso é × `JumpFlatK`, para ficar como antes. Teste: alturas iguais à tabela acima; nas 27 pistas, IA 60 · 100 · 130 · 180, nenhuma queda no vão e duas saídas da IA 60 (erro de propósito, `global-8` e `nacional-c5`).

**Voo guiado pelo ímã (106.2).** No máximo o voo ainda passava muito da rampa: numa pista de 8 com salto de vão 3, reta e curva inclinada, o carro decolava a 33,6 e pousava 15 células depois, na segunda curva, seguindo o traçado da curva pelo ar. Agora a gravidade do voo é `AirG(v, peça) = max(JumpG·G/JumpFlatK, 2·v·vy/dmax)`, com `dmax = (vão + JumpReach·JumpLand)·Scale` e `JumpReach 0,1`: rápido, o ímã puxa mais e o voo volta à altura da ponta logo no começo da rampa de pouso. Nesse caso o voo tem sempre a mesma forma, e o tranco é multiplicado por √(gravidade normal / `AirG`), o de quem chega no limite. `AirReach` (IA) usa o mesmo `AirG`. Calcula-se de `v` (que não muda no ar) e da peça, então o online não precisa de campo novo. Com 0,05 o pouso caía tão perto da ponta que a conferência da ponta (−0,03) contava queda no vão; com 0,35, o pouso numa parte mais plana da rampa tirava 60% da velocidade.

Teste: a pista acima, gatilho a 100 · 70 · 55%: decola a 33,6 · 23,5 · 18,3, pousa a 3,2–3,3 células da peça (na rampa de pouso), altura 1,2, derrapagem 0,5–0,6, sem perder velocidade. As 27 pistas da carreira (108 provas): nenhuma queda no vão, uma saída (IA 60 na `nacional-c5`). A altura do voo na de 8 caiu para 0,6–1,2.

**IA no salto** (`AiDrive`, junto com a seção 105):
- `JumpAi` (7,5 · 8,5 · 9 por vão, × `Speed`) é a velocidade mínima na ponta (`jumpMin`), e vale também para `needCurve`. Antes o mestre podia frear por uma curva antes da rampa e decolar abaixo dela.
- Depois da ponta (`pastTip`), as curvas não entram na conta: a IA vai no máximo e cuida delas depois do pouso. Rápido, o carro passa por cima da curva; devagar, pousa nela.
- **Pouso na subida de outra rampa:** o tranco tira até 60% da velocidade, e a lenda na `global-c3` pousava assim depois do vão 2 (16,8 → 6,7), decolava devagar e caía no vão 3. Agora a IA calcula o voo (`AirReach`: da ponta até voltar à altura do chão, com `JumpFlatK`). Se o pouso no máximo cai na subida de uma rampa, ela procura por bisseção a velocidade que pousa `JumpLandRoom 0,5` célula antes. Se nem a mínima dá, vai no máximo.
- Na reta, sem curva à vista (`needCurve` infinito) ou com o salto à frente, o mestre não freia por derrapagem: ela baixa sozinha.
- `AiSlipCare 0,5`: derrapando acima disso (depois de um pouso), a IA comum não entra na curva acima do limite (m ≤ 1). A IA 100 saía uma vez por volta na `regional-1` e na `nacional-c1`, 0,6 s depois do pouso.

**Teste** (`Editor/SaltoTeste.cs`; `Run(pista, qualidade, voltas, native)`, IA sozinha, 4 voltas): as 27 pistas com salto da carreira, todas de 6 ou 8 faixas, no tamanho delas, IA 60 · 100 · 130 · 180. Resultado: nenhuma queda no vão e uma saída só (IA 60 na `global-3`, erro de propósito). A ordem dos tempos ficou certa: na `global-c5`, 15,58 · 15,38 · 14,38 para 100 · 130 · 180. A clube-2 (sem salto) ficou como na seção 105: 1,5 · 0,6 · 0,3 saídas por prova.


## 107. Desafios semanais

Specs: `docs/desafios.md` (design, com o protótipo das telas em `desafios.html`) e `docs/desafios-tecnico.md`.

**O que é.** Toda semana tem 7 pistas de 2 faixas. Abre uma por dia, à 00:00 UTC, a partir da segunda, e todas fecham na segunda seguinte. Em cada pista o jogador corre sozinho contra o fantasma do 1º (ou de quem escolher), e vale a melhor volta. O placar geral da semana é a média das melhores voltas: quem correu mais pistas fica na frente e, entre quem correu o mesmo número, ganha a menor média. Os dois placares têm as abas Global e Amigos, e o top 10 do geral ganha moedas quando a semana fecha. O desafio fica liberado desde o início, pela opção **Desafios** do menu inicial (`BuilderPanel.Mode.Desafio`). Só funciona por completo com a Steam; sem ela, os tempos ficam locais e vão quando a Steam volta.

**Baterias.** Cada pista tem 3 baterias grátis por semana (`Desafios.BateriasGratis`). Cada bateria a mais custa 500 moedas (`PrecoBateria`), e o botão pede um segundo clique para confirmar. Uma bateria tem 5 voltas (`VoltasBateria`); vale a melhor volta dela, e no placar vale a melhor de todas as baterias. Esc no meio encerra a bateria, que conta como usada. Fora das baterias, o **Treino** é livre, com fantasma e voltas sem fim, mas não grava nada nem vai para o placar. O rival é escolhido no cartão (1º, meu melhor ou nenhum) ou em "escolher rival" numa linha do placar. As baterias usadas por pista ficam em `desafios/baterias.json`; as moedas saem da carteira na largada. Testado no Play: a bateria oficial acabou sozinha depois das 5 voltas e voltou para a tela da pista. A 2ª e a 3ª saíram de graça, a 4ª custou 500 (6240 → 5740) e, com 100 moedas, a extra é recusada.

**Voltas por bateria no pacote.** Cada semana do calendário tem `voltas` (`DesafioSemana.voltas`; 0 ou ausente = `VoltasBateria`, 5). O número vai no `desafios.json` assinado e no `DesafioDia.voltas`, então dá para mudar para 10 sem atualizar o jogo; versões antigas ignoram o campo. O número entra em **Autorama > Desafios > Nova semana** ("Voltas por bateria"; começa com o valor da última semana). O `Publicar` recusa mudar as voltas de uma semana já aberta e grava `voltas`, `gratis` e `preco` no `pagina.json`, e o `index.html` do repositório `autorama-desafios` mostra essas regras em cada semana.

**Volta com saída de pista não gasta volta.** Na bateria oficial, `RaceSim.offFree = true`. Em `CountLap`, se o carro saiu da pista na volta (`offs > lapOffs`), a volta passa, mas não conta: `CarState.lostLaps` sobe e `laps = cross − lostLaps`. Assim `set.laps` fica no limite (5) e o contador "VOLTA 3/5" só anda nas voltas que valem; a chegada é `laps >= set.laps`. `CarState.lapLost` diz se a última volta teve saída. O desafio usa `cross` onde precisa da volta física (fração do fantasma, trilho da volta nas pistas ímpares). Essa volta também não vale como melhor volta nem fantasma (`DesafioGhostLap`). O toast avisa: "Volta perdida: saída de pista. Ela não conta para as 5 voltas." Fora do desafio, `offFree` fica falso e a física continua igual. No treino não muda nada, porque as voltas não têm fim.

**Lista das voltas na barra da corrida** (`DesafioVoltas`, classes `d-laps`, `d-lap`, `d-lap--best`, `d-lap--lost`). Embaixo do "seu melhor", cada volta da bateria aparece com o tempo ("Volta 2   5,312"). Só as voltas que valem ganham número (1 a 5). A melhor fica em verde. A perdida fica em vermelho, sem número: "✗   6,39 s   perdida · saída de pista". No treino aparecem só as 10 últimas, sem marca de perdida. O cabeçalho mostra a volta que está valendo: "BATERIA 2 · volta 3 de 5 · vale a melhor", com as perdidas fora da conta. Teste (`DesafioTeste`, pista do 1º dia de 2026W48, `laps = 2`, voltas alternadas no fundo e com a IA 150, recolocando o carro): sem `offFree` a prova acaba em 2 voltas (3 saídas); com `offFree`, em 4 voltas fechadas, 2 contadas (`laps` = 2, o limite) e 2 perdidas (6 saídas). Os 57 testes passam.

**A volta da largada não conta.** Com `offFree`, a 1ª volta (saída parada do grid) é de aquecimento: `CarState.lapWarm`, entra em `lostLaps` e não vale como melhor volta nem fantasma. Enquanto ela corre, o relógio grande mostra "LARGADA" e o cabeçalho, "BATERIA 2 · volta da largada · não conta". Quando ela fecha, o quadro do jogador pisca "VALENDO!" e o toast diz "Valendo! A partir de agora contam as 5 voltas." Na lista ela aparece apagada (`d-lap--warm`): "Largada   6,90 s   não conta". Assim a bateria tem a largada mais as 5 voltas lançadas. Teste: com `offFree`, a 1ª volta fechada tem `lapWarm` e `laps` continua 0.

**Milésimos no desafio.** `RaceController.Fmt` usa `Casas` casas decimais: 2 em todo o jogo e 3 enquanto o modo Desafio está aberto (`DesafioAlways` liga e desliga). Isso vale para a barra, as fichas, os avisos e o placar. `Desafios.Ms` (o placar, em ms) sempre mostra 3: `5473` → "5,473 s" e `65042` → "1:05,042". O placar da Steam já guardava em ms; só a exibição mudou.

**Regras da corrida** (`Desafios.Base`):
- `vmax 17`, `grip 43`, `ramp 0.5` (os números da partida rápida, `MM_RULES`), sem turbo, sem batida; `laps 5` na bateria e `999` no treino.
- Ajuste do carro livre, por pista (`desafios/carros.json`), sem turbo nem níveis da garagem.
- Todos largam no trilho da pista (`"trilho"` no calendário, 1 ou 2), pelo `RaceSim.laneMap`, que é novo. Com `laneMap = null`, a física fica bit a bit igual.
- Com número ímpar de cruzamentos, as voltas alternam o trilho e são iguais para todos.

**Hora.** `Desafios.Agora` é a hora dos servidores da Steam (`SteamUtils.GetServerRealTime`); o relógio do PC só vale sem Steam. A semana é ISO, no formato `2026W49` (`Semana`, `Inicio`, `Deslocada`, `DiasAbertos`).

**Placares Steam** (`Online/Steam/DesafioBoard.cs`): uma fila de pedidos com timeout de 15 s e leitura com cache de 30 s.

| Placar | Nome | Pontuação | Detalhes |
|---|---|---|---|
| pista | `desafio-<semana>-<dia>-<identidade>` | ms da melhor volta, `KeepBest`, crescente | versão, motor, pneu, bolha, chassi, modelo, trilho em que a volta começou, FNV da fita, HMAC (8 ints) |
| geral | `desafio-<semana>-geral` | `(7 − pistas) × 10.000.000 + média em ms`, `ForceUpdate` | versão, número de pistas, os 7 tempos, HMAC |

O fantasma (`GhostFile` em JSON, com GZip, uma amostra sim e outra não pelo `DesafioBoard.Compacto`; a cópia local fica inteira) vai para a Steam Cloud (`desafio-<semana>-<dia>.json`, `FileShare`) e é anexado à entrada com `AttachLeaderboardUGC`.

Na leitura, o jogo confere:
- a assinatura (`Desafios.CheckPista`/`CheckGeral`, com chave própria, do jeito do Elo);
- a volta mínima (`VoltaMinima`: o trilho mais curto inteiro na melhor final, × 0,85);
- o fantasma baixado (`DesafioBoard.Bate`: tempo, ajuste, FNV e a fita cobrindo a volta);
- no geral, os 7 tempos batendo com os placares de pista (`ConferirGeral`, por `DownloadLeaderboardEntriesForUsers`).
- **A minha linha no geral** mostra os meus tempos daqui (`MeusTempos`, dos fantasmas) e a média deles, não o que a Steam guardou. O destaque dourado de cada dia conta os meus tempos também. Se o geral da Steam tem outra pontuação para mim (o envio se perdeu), o placar global manda o geral de novo (`EnviarGeral`), uma vez por semana e pontuação na sessão (`dGeralReenvio`). Antes, quem era 1º num dia via o dourado no tempo de outro piloto, porque a linha dele vinha da Steam e a minha estava velha ou tinha caído na conferência.
- Com o placar aberto (geral ou pista, sem o histórico), o relógio de cada segundo do `DesafioAlways` pede a tabela de novo (`DesafioBoard.Geral` ou `Pista`). A leitura só vai à Steam quando passou o `Fresco` (30 s), e a chegada sobe o `Version`, que redesenha a tela. Antes, a tabela só era relida quando a tela era redesenhada por outro motivo: com ela parada, as voltas dos outros não apareciam até trocar de aba.
  - A minha linha não passa por essa conferência, porque os tempos são os meus fantasmas e fui eu que os enviei.
  - Se um download falhar, ninguém é recusado: a linha fica para a próxima leitura.
  - A recusa vale por 30 s (`ReConfere`). Depois, a linha é conferida de novo, porque o placar de pista da Steam demora a mostrar uma volta recém-enviada e o geral chega antes.
  - Antes, as duas coisas recusavam a linha até reabrir o jogo, e o jogador às vezes sumia do geral. Ele aparecia embaixo do "· · ·", com "—" no lugar, mesmo estando em 1º (2026-11-29).

Linha reprovada some e as posições são renumeradas.

Os fantasmas locais ficam em `fantasmas/desafio_<semana>_<dia>_<hash>.json` (no nome do arquivo, `|` vira `_`). A identidade da corrida livre não mudou. `GhostFile` ganhou `startLane`, `frac` (a fração da volta em cada amostra, para a diferença no HUD) e `enviado`.

**Histórico e prêmio.** `DesafioBoard.AtualizarHistorico` lê o top 20 do geral das 8 semanas fechadas que faltam, no máximo 5 por vez, confere e guarda o top 10 em `desafios/historico.json`. O nome gravado é o da hora da busca e, para quem não é amigo, pode ser o "…" de quando a Steam ainda não mandou o nome. Por isso a tela mostra `DesafioBoard.NomeHist`, que pede o nome de novo (`Nome` repete o pedido a cada 10 s) e, quando ele chega, troca no arquivo. `Premios` paga `Desafios.Premio` (5000, 3500, 2500, 2000, 1800, 1600, 1400, 1200, 1000, 800) direto na carteira, fora do limite diário. Cada semana conferida entra em `Carteira.D.desafiosPagos` e paga uma vez só. O aviso é uma notificação no canto superior direito (`PremioMostrar`), no menu inicial ou na tela do desafio.

**Telas** (`Race/RaceController.Desafio.cs`, classes `d-*` no `Construtor.uss`): tela cheia por cima da mesa, como a carreira (`HideChrome`).
- **Abas:** Geral + 7 dias (✓ já tem tempo, ● hoje, 🔒 fechada) e o botão Histórico.
- **Geral:** posição, nome, média e os 7 tempos. O melhor de cada coluna fica em amarelo, e cada posição mostra o prêmio.
- **Pista:** à esquerda, um cartão com a miniatura, o carro e três botões: correr contra o 1º, sem fantasma e contra o meu melhor. À direita, o placar, com "correr contra" em cada linha.
- **Corrida:** uma barra no canto com o rival, a diferença para ele (verde à frente, laranja atrás) e o meu melhor. Esc volta. Na volta melhor, o painel do piloto mostra "Novo melhor! 3,54 s · enviando…" e, quando a Steam responde, "· sobe para Nº" (`DesafioBoard.Subiu`, com `m_nGlobalRankNew`). O texto de cima mostra "VOLTA n", sem total.

**Entrega das pistas, sem atualizar o jogo.** É um arquivo assinado no GitHub Pages: `https://andrescapinelli.github.io/autorama-desafios/desafios.json` (repositório `autorama-desafios`), no formato `{dados, assinatura}`. A assinatura é RSA-2048 SHA-256 PKCS#1, sobre a string `dados`.

`Core/DesafioEntrega.cs` baixa o arquivo ao entrar no modo, uma vez por sessão, e só aceita se:
- a assinatura bate com a chave pública (`Modulo`);
- a versão não for mais nova que a do jogo;
- todas as pistas das semanas estiverem no pacote;
- o `gerado` não for mais velho que o da cópia.

O arquivo aceito vai para `desafios/publicado.json`. A semana sai do pacote publicado; se não estiver nele, da reserva do jogo (`Resources/Desafios/calendario.json` e `pistas/`); se não, do rodízio sobre todas as pistas conhecidas.

**Editor** (`Editor/DesafiosEditor.cs`, menu **Autorama > Desafios**):
- **Adicionar pista da biblioteca…:** põe a pista no primeiro dia livre. A sexta (dia 5, `DesafiosEditor.Sexta = 4`) é da pista longa: com a volta da IA 150 a partir de 28 s (`LongaAdd`) a pista só entra numa semana com seg–qui cheios e a sexta livre (se não há, fica só copiada); a comum nunca entra na sexta, e a semana espera a longa.
- **Nova semana…:** escolhe as 7 pistas e o trilho de cada uma.
- **Conferir calendário:** confere, em cada pista, 2 faixas, se fecha, o destaque, a IA 150 em 4 voltas (aviso fora de 3 a 15 s; na sexta, fora de 30 a 40 s, `LongaMin`/`LongaMax`: **erro**, que barra o Publicar, nas semanas que ainda não abriram; aviso na atual e nas passadas. Volta de 30–40 s pede ~450–600 células de pista, pela escala do `autodromo`: 173 células, 11,5 s) e os tempos por paridade; em cada semana, a variedade (≥ 2 cruzamentos, loop ou parafuso, salto, destaque principal sem repetir); e os buracos e as próximas 8 semanas.
- **Gerar chaves:** uma vez só. A privada vai para `%USERPROFILE%\.autorama\desafios-privada.json` (faça backup); a pública é escrita no `DesafioEntrega.cs`.
- **Publicar…:**
  - monta o pacote da semana atual em diante, mais as 8 semanas fechadas, porque o histórico precisa dos placares delas;
  - recusa mudar uma semana já aberta;
  - assina e confere com a chave do jogo;
  - grava `desafios.json`, `pagina.json` e `pistas/<id>.svg` (a vitrine do `index.html`) na pasta do repositório. Depois, commit e push.
  - o `pagina.json` vai da semana passada em diante e leva, por pista, o nome do placar (`board`) e a volta mínima em ms (`minimo`); por semana, o placar geral (`geral`). Isso serve aos placares no site.

**Placares no site.** O site não lê a Steam. A Action **Placares** do `autorama-desafios` (`.github/workflows/placares.yml`, a cada 20 minutos, nos servidores do GitHub) roda `ferramentas/placares.js`. O script lê a página pública dos placares (`steamcommunity.com/stats/<app>/leaderboards/<lbid>/?xml=1`; a lista `…/leaderboards/?xml=1` dá o `lbid` pelo nome) e o nome de cada jogador no perfil público (`/profiles/<id>/?xml=1`), sem chave. Ele aceita só o que o `DesafioBoard` aceitaria: versão, assinatura HMAC (a mesma `SignKey`), volta mínima e, no geral, os 7 tempos batendo com os placares das pistas. O `placares.json` sai com o top 10 de cada pista e do geral, e só é commitado quando muda; depois a Action pede um build do Pages. O `index.html` mostra o top 5 em cada pista aberta, o geral da semana e o resultado final da semana passada. Os jogadores não enviam nada a mais, e a Steam recebe umas 8 leituras a cada 20 minutos, qualquer que seja o número de jogadores.
  - **O Spacewar (480) não tem página pública de placares.** Nem a lista nem o placar pelo id: `desafio-2026W48-1-ae13fea6`, `lbid 21821620`, dá a página de erro "No stats are available". Por isso a Action roda, avisa "nada gravado" e o site fica sem tempos. Com o AppId do jogo, troque `STEAM_APP` no workflow.
  - Testes:
    - a assinatura do Node bate com `Desafios.SignPista`/`SignGeral` (os mesmos 8 inteiros);
    - com o TF2 (440), o script leu a lista (179 placares) e as entradas, e as recusou por falta da assinatura;
    - o site foi testado com um `placares.json` de mentira: o top 5 por pista, o geral, nomes com HTML escapados e, sem o arquivo, nada a mais na página.
  - Falta conferir o formato dos `details` no XML (hexadecimal de int32 little-endian, o que o script supõe) num placar do jogo de verdade.

`GerarPistas()` gera as 28 pistas da equipe (4 semanas, 2026W48 a 2026W51) pela notação do `CareerTracks` e monta o calendário de reserva.

**As pistas.** Sexta é dia de pista longa: volta da IA 150 de 30 a 40 s, com as mesmas 5 voltas por bateria (~3 min). Nos outros dias, voltas da IA 150 de 4 a 7 s, a escala das pistas da carreira (a faixa de 10 a 25 s da spec virou 3 a 15 s).

**Regra do fundo** (`Info.fundoSai`, erro no **Conferir**): o carro, com o gatilho em 100% o tempo todo, precisa sair da pista antes de completar 3 voltas, numa simulação na base do desafio a partir do trilho da pista. Uma pista que dá para fazer no fundo não pede nada do piloto. As primeiras eram quase todas ovais de curva inclinada, e 10 delas (W49–W51) passavam inteiras no fundo.

A W48 também foi refeita: 5 das 7 pistas tinham o mesmo desenho, um oval comprido com o destaque numa reta, porque o Q fechava sempre com as mesmas duas curvas. As novas usam curvas planas e formas variadas (nó, T, triângulo, L, caracol, grampos, S).

**`Previa(pasta, "id#nome#peças", …)`** desenha as candidatas: um SVG e uma ficha por pista (peças, comprimento, IA, em quanto tempo sai no fundo e os destaques) num `index.html`, sem gravar nada no projeto. **`Publicar(conferir, trocarAberta)`** deixa mudar a semana em andamento, mas só enquanto ninguém joga.

Teste: nas 28 pistas, o carro no fundo sai de 0,7 a 4,8 s depois da largada. A conferência dá 0 erros e 1 aviso (a W50 repete a curva em C como destaque principal).

**Pistas de velocidade (107.x, desde a W49).** Cada semana tem duas pistas em que vale mais a velocidade final do que as curvas: retões compridos, curvas longas inclinadas que passam no fundo e um ponto de freada só (curva em C, chicane de meias curvas ou um par de curvas planas). Medida: a IA 150 na base do desafio, contando o tempo da volta acima de 85% da velocidade máxima (`17 · Speed`). Nas 28 pistas de antes, isso dá de 16 a 56% (o duplo loop chega a 86%). Desenhadas com o código de peças do `CareerTracks` e fechadas pelo Q:

| Semana · dia | Pista | Volta da IA | > 85% | Sai no fundo |
|---|---|---|---|---|
| W49 · 1 (no lugar de `ferradura`) | `grande-retangulo` | 8,35 s | 79% | 4,9 s |
| W49 · 5 (`caracol-inclinado`) | `oval-cruzado` (2 cruzamentos) | 6,27 s | 70% | 2,6 s |
| W50 · 2 (`grampo-do-lago`) | `autodromo` | 11,48 s | 75% | 4,8 s |
| W50 · 5 (`cotovelos`) | `feijao-veloz` | 6,93 s | 60% | 2,9 s |
| W51 · 1 (`ziguezague`) | `reta-dos-ventos` | 6,57 s | 75% | 2,9 s |
| W51 · 6 (`arena-noturna`) | `voo-do-retao` (salto) | 9,33 s | 60% | 5,3 s |

As pistas trocadas continuam em `pistas/` e entram no rodízio. Com a troca, a conferência dá 0 erros e 0 avisos (acabou a curva em C repetida da W50). As curvas longas de raio 2,5, mesmo planas, passam no fundo nessa base. Por isso o oval puro (só retas e curvas longas) é recusado pela regra do fundo e precisa do ponto de freada.

**No Editor** (`RaceController.DEditor` = `Application.isEditor`): os 7 dias da semana ficam abertos (`AbertosDe`), e as abas ganham ◀ ▶, que trocam de semana (`dEdDesloc`, em `SemanaDe`), passadas e futuras. Nenhuma volta vale: a bateria não é gasta nem cobra moedas, e `DesafioGhostLap` não grava o fantasma nem envia à Steam. A bateria corre igual (5 voltas, largada que não conta), só que não fica nada. No jogo compilado, tudo como antes.

**Zerar um dia** (`DesafioPista.zera`, `"zera"` no calendário). Na Steam não dá para apagar a entrada de outro jogador: isso pede a chave de publisher, e o jogo roda no Spacewar (480). Com `zera = n > 0`, o placar e o fantasma do dia ganham `-z<n>` (`DesafioDia.Board`, `GhostKey`), e o dia começa vazio. O geral de quem tinha tempo nesse dia fica recusado na conferência (`ConferirGeral`: o tempo não está no placar da pista), até a pessoa mandar o geral de novo, já sem aquele fantasma. Usado em 2026-12-01 na W49, dias 3, 4, 6 e 7, que o botão de teste deixava correr antes da hora. A sexta trocou de pista, então já tem placar novo.

**Sextas longas** (2026-12-01, a 3ª versão, inspirada em circuitos de verdade, sem copiar nem usar os nomes): `sexta-oito-da-ponte` (W49, oito com a reta oposta passando por cima em X, esses, grampo, chicane; 440 células, IA 30,27 s), `sexta-curva-do-sol` (W50, anti-horária, reta no alto, S descendo, reta oposta, miolo com grampo e subida até a reta; 445 células, IA 30,31 s) e `sexta-vale-vermelho` (W51, horária, grampo logo depois da largada, vale e subida forte até a reta longa no alto, grampo lá em cima descendo, retorno com chicane; 366 células, IA 25,97 s). A sexta pede volta da IA de 25 a 90 s (`LongaMin`/`LongaMax`; `LongaAdd` 23 s). A `duplo-loop` (W49, domingo) passava no fundo e trocou as curvas inclinadas por planas (80 células, IA 5,35 s). Conferência: 0 erros.

**Desenhar pela notação com imagem.** `DesafiosEditor.Pontos("<peças>", fechar)` devolve o traçado em pontos `x,y,z,peça;…`. Um script Python com Pillow desenha em PNG (y invertido para ficar como no jogo, cor pela altura, número das peças de 5 em 5) e dá para ver cada mudança. No jogo, `d` é curva à direita.

**Desenhar pistas de desafio.**
- **No construtor do jogo** (o caminho principal): no Editor, o construtor é livre (`Progresso.ApplyGate`: todas as peças, mesa de 120, sem pagar, o Q usa todas). A janela **Autorama > Desafios > Desenhar pistas…** (`Editor/DesafiosJanela.cs`), com o jogo no Play, mede a pista do construtor meio segundo depois de cada mudança (`AnalisarPista` com a IA: comprimento, volta da IA 150, regra do fundo, destaques). Ela escolhe a semana (as do calendário e as 6 seguintes), o dia e o trilho da largada, e avisa: faixa de tempo (sexta 25–90 s, demais 3–15 s), destaque principal repetido na semana e dia já aberto. **Gravar** chama `DesafiosEditor.GravarNoDia` (pista em `Resources/Desafios/pistas`, id pelo nome, troca a do dia; semana nova ganha dias vazios, que o Conferir aponta). **Abrir a pista do dia no construtor** carrega a do dia para editar.
- **No Editor, a tela de desafio lê o calendário e as pistas do projeto antes do pacote publicado** (`Desafios.SemanaDef`, `Desafios.Pista`): o que você grava aparece na hora no Play.
- **Pela notação** (as pistas da equipe, `Pistas` no `DesafiosEditor`): `Mapa("<peças>")` desenha em texto o traçado sem fechar ('-' chão, '=' alto, '#' ponte, '*' sobreposição no mesmo nível, 'S' largada, 'E' ponta, com a pose da ponta) e `Sondar("<peças>")` fecha e mede. Fechar à mão perto da largada (com `Md t t t Me` para deslocar 5 células de lado) evita que o Q dê uma volta grande e estoure a mesa.

**Virada do dia para teste** (removida em 2026-12-01): havia um botão "+1 dia (teste)" com `Progresso.Teste`; saiu porque deixava correr, e gravar no placar, os dias ainda travados.

**Fantasma que não foi compartilhado.** Quando o `FileShare` falha, o tempo sobe sem anexo e a `GhostFile` local fica com `semFantasma = true`. Toda vez que a tela do desafio abre, o `Pendentes` tenta de novo: compartilha o arquivo e anexa o fantasma, mesmo que o KeepBest não mude (`EnviarVolta(d, g, deNovo: true)`). Ao abrir uma pista, se a sua linha do placar não tem fantasma e o tempo bate com o da cópia local, o jogo também tenta de novo, uma vez por sessão (`dReanexo`); isso cobre as voltas enviadas antes do campo `semFantasma`. **Fantasma montado no tempo do líder.** Quando o fantasma do rival não vem (não foi compartilhado, o download falhou), a corrida usa um fantasma montado que faz a volta no tempo dele, com o placar ainda contra o tempo de verdade:
- **A volta:** é o seu melhor fantasma da pista; sem ele, uma volta lançada da IA 150 na base do desafio, sem cena e com semente fixa, largando no trilho da pista. Numa pista com número ímpar de cruzamentos, é a 3ª volta, que começa no mesmo trilho da 1ª (`RaceController.VoltaIa`).
- **O tempo:** é ajustado com `NoTempo(g, lap)`. Cada amostra tem o tempo multiplicado por `lap / g.lap` e a velocidade dividida pelo mesmo número; a fração da volta (`frac`) não muda, então a diferença no HUD mostra quanto você está do tempo dele.
- **Onde aparece:** o cartão mostra "fantasma montado no tempo dele", e o toast da largada diz o tempo.
- **O rival "1º":** agora é sempre o topo do placar, com fantasma ou sem. Se o topo é você, o fantasma é o seu.
- **Testes** (`DesafioTeste`, 54 de 54): a IA fecha a volta na grampos-do-porto em 5,933 s, a `frac` vai de 0 a 1 e, no tempo de 5,053 s, a fita fecha em 5,053 s, com a `frac` igual.

Visto no Spacewar em 2026-11-28: na grampos-do-porto, o 1º (outra conta, 5,053 s) e você (5,119 s) estavam no placar sem fantasma, e a corrida largava sem rival. A nova tentativa recebeu `k_EResultLimitExceeded` de novo, porque o limite é do Spacewar, e a volta continua marcada para tentar outra vez. No app de verdade, o limite é o da cota do Steamworks.

**O seu fantasma.** Quando o rival é a sua própria linha (você é o 1º ou escolheu "Meu melhor"), o fantasma vem da cópia local, que é a inteira. Ela só vale se o tempo bater com o do placar, porque o `fnv` do placar é o da fita compactada. Sem a cópia, por exemplo noutro computador, ele é baixado da Steam como o de qualquer piloto. O `SteamDesafioTest` confere isso: apaga a cópia local, o fantasma vem da Steam e o teste passa (28 verificações, 2026-11-28).

**Sem fantasma, o tempo vai mesmo assim.** Se a gravação na Cloud ou o `FileShare` falharem, o tempo sobe para o placar sem anexo, e os outros veem a linha com "escolher rival" desligado. Com a cota cheia, o jogo apaga os outros fantasmas `desafio-*` da Cloud e tenta de novo (`AbrirEspaco`).

No Spacewar, 2026-11-28: uma volta sua de 5,12 s ficou presa em "enviando…". Dois motivos:
- a Cloud de 4 KB tinha um fantasma antigo ocupando espaço;
- o `FileShare` respondeu `k_EResultLimitExceeded`, porque o Spacewar limita os compartilhamentos e os testes gastaram esse limite.

Com a correção, o tempo entrou em 1º sem fantasma. Fantasma compactado: 1,96 KB com GZip (antes, 3,6 KB).

**Steamworks (app de verdade).** Ligar o Steam Cloud com uma cota que caiba os fantasmas: cerca de 5 KB por volta em JSON (menos com GZip), 7 por semana; os de mais de 8 semanas são apagados (`Limpar`). No Spacewar (480) a cota é de só 4 KB, por isso o teste usa uma fita de 10 Hz.

**Testes.**
- `Editor/DesafioTeste.cs` (`script eval`, `Autorama.DesafioTeste.Run()`): 47 testes, 0 falhas. Cobrem:
  - semana ISO na virada do ano, dias abertos, pontos, empacotar e desempacotar, assinatura e a conferência do fantasma;
  - entrega: o envelope assinado passa; pacote mexido, outra chave ou pista faltando são recusados; a chave do jogo tem 2048 bits;
  - a ordem pacote > reserva > rodízio, e o rodízio;
  - `laneMap`: largando no trilho 2 numa pista com 1 cruzamento, os lados das voltas saem +0,25, −0,25, +0,25…;
  - a volta mínima abaixo da IA nas 7 pistas.
- `Editor/SteamDesafioTest.cs` (Spacewar, semana falsa 2020W02), tudo ok:
  - envio da volta com o fantasma e do geral;
  - leitura: assinatura e volta mínima passam, fantasma anexado;
  - download e conferência do fantasma;
  - geral com o tempo da pista;
  - geral forjado (2020W03: assinado certo, mas sem a entrada no placar da pista) reprovado pela conferência cruzada;
  - `Limpar` apaga da Cloud o fantasma de 2019W40 e mantém o de 2020W02;
  - aviso da posição nova num placar novo: "sobe para 1º";
  - histórico e prêmio (1º, +5000), pago uma vez só.
- Defeito achado por esse teste: logo depois de recarregar os scripts, `TodasPistas` lia a cópia publicada no meio da montagem, e a leitura (`Esquece`) zerava a lista (NullReferenceException). Agora a cópia é lida antes e a lista é montada numa variável local.
- Aviso do prêmio: notificação no canto superior direito (`.d-notif`), sem escurecer a tela. Como janela no meio, ela ficava embaixo do logo (`StartLogo` tem desenho próprio) e o logo não deve sumir.
- No Play mode, com a IA pilotando o carro 0 na Oito da Serra: a volta gravada deu 3,535 s, com 103 amostras e 103 frações, e a diferença no HUD contra esse fantasma apareceu (−0,154 e −0,292).

## 108. Derrapagem em pêndulo no S

Antes, a derrapagem (`CarState.slip`) era um número só, sem lado. No S (curva para um lado emendada numa curva para o outro, sem reta), a derrapagem da primeira curva passava inteira para a segunda e somava com a nova. Saindo da plana acelerando, o carro chegava na inclinada já "devendo" derrapagem e rodava. Para piorar, o desenho virava o carro de um lado para o outro de uma vez (até `YawMax 38°`), porque `CarState.side` trocava no primeiro ponto da curva nova.

Agora `side` é o lado para onde a traseira está, não o sentido da curva. Quando a curva vira de sentido com a traseira ainda para fora da anterior (`RaceSim.Step`, logo depois do `ratio`):

```csharp
int turn = q.k > 0f ? 1 : q.k < 0f ? -1 : 0;
if (turn != 0 && turn != c.side && c.slip > 0f)
{
    float up = ratio > 1f ? (ratio - 1f) * SlipGain * su.Slip * dt : 0f;   // excesso da curva nova
    float back = SlipDecay * su.Decay * dt + up;                           // a força nova traz a traseira ao meio
    if (back < c.slip) c.slip -= back;
    else { c.slip = Mathf.Min(up, back - c.slip); c.side = turn; }         // o que sobra enche do outro lado
}
else { if (turn != 0) c.side = turn; /* a conta de sempre */ }
```

- A traseira passa pelo meio (derrapagem 0) antes de sair para o outro lado, e o desenho (`SlotPose`) gira sem salto.
- Numa curva sozinha, em curvas seguidas para o mesmo lado e com a derrapagem em 0 na troca, a conta é a de antes, bit a bit. Nenhuma constante mudou.
- As pistas da calibração do ajuste (`SetupCalib`) só têm curvas para um lado, menos o oito, que deu o mesmo tempo. Por isso a calibração não precisou rodar de novo.
- O online manda `slip` e `side` no snapshot como antes (`NetSync`); o formato não muda.
- Os fantasmas e recordes gravados antes podem ter um S mais lento que o possível agora. O jogo não foi lançado; os fantasmas dos desafios publicados devem ser regravados.

Teste: `Editor/PenduloTeste.cs`. Pista S com a largada, uma reta comprida, duas curvas longas planas para a direita, duas inclinadas para a esquerda e uma reta curta (o Q fecha o resto). O carro entra na plana a `e` × o limite dela, segura e afunda o gatilho a `d` células do fim da plana. O número é a maior derrapagem na inclinada (X = saiu), antes → depois, no trilho 0 (por fora na plana e por dentro na inclinada):

| entra | fundo a 0 | 0,5 | 1 | 2 |
|---|---|---|---|---|
| 0,95× | 0,25 → 0,25 | 0,29 → 0,29 | 0,35 → 0,35 | 0,46 → 0,46 |
| 1,00× | 0,29 → 0,29 | 0,32 → 0,32 | 0,37 → 0,37 | 0,50 → 0,49 |
| 1,05× | 0,32 → 0,32 | 0,37 → 0,37 | 0,40 → 0,40 | 0,80 → 0,50 |
| 1,10× | 0,40 → 0,40 | 0,56 → 0,40 | 0,77 → 0,44 | **X → 0,47** |

No trilho 1 (por dentro na plana), nada mudou: de 0,12 a 0,41. Só muda quem sai da plana derrapando; quem entra rápido demais na inclinada continua saindo. `PenduloTeste.Voltas()`: o piloto da calibração deu tempos iguais no S inclinado (12,567/12,300 s em 3 voltas), no S plano (13,567/13,133 s) e no oito (12,300 s). A IA teve as mesmas saídas por volta (ia60 0,15, ia100 0,05, ia150 e ia200 0) e a mesma volta, menos a ia150 no S, que ficou mais rápida: 4,53 → 4,41 s no inclinado e 4,53 → 4,49 s no plano.

## 109. Limite de quadros e a GPU que cai

**O sintoma.** Às vezes, jogando, as ventoinhas disparam, a imagem apaga e não volta; só fechando o jogo. Em alguns casos o PC reinicia sozinho.

**O que os registros mostram (29/11/2026).**

- O projeto não tinha limite nenhum: `vSyncCount: 0` nos dois níveis do `QualitySettings.asset` (Mobile e PC) e nenhum `Application.targetFrameRate` no código. A GPU (RTX 3080) ia a 100% em qualquer tela, até no menu e no construtor.
- `Editor-prev.log` da sessão que caiu hoje: `d3d12: swapchain present failed (887a0005)` (`DXGI_ERROR_DEVICE_REMOVED`), `Device removed reason (887a0007)` (`DXGI_ERROR_DEVICE_RESET`), memória de vídeo sobrando (432 MB de 9,7 GB), depois `Unrecoverable D3D12 device error!` e o crash. A Unity não recupera a perda do dispositivo no D3D12: a janela fica preta até fechar, e a caixa de erro não aparece porque é chamada fora da thread principal.
- O Windows registrou 8 reinícios sem desligamento correto em 30 dias (Kernel-Power 41, `BugcheckCode 0`: sem tela azul) e nenhum TDR (evento 4101), nenhum erro de `nvlddmkm`, nenhum WHEA, nenhum minidump nem LiveKernelReport. Três deles vêm de 15 a 20 s depois de um crash do Editor (`%LOCALAPPDATA%\Temp\Unity\Editor\Crashes`): 15/11 12:55:02 → boot 12:55:22, 15/11 15:34:12 → 15:34:31 e 29/11 15:48:17 → 15:48:33.
- O driver é de 29/09/2026 (32.0.16.1742). O MSI Afterburner não tem overclock (a curva salva só difere ±15 MHz do padrão, variação de temperatura), mas o limite térmico está em 90 °C (padrão 83).

**Causa provável.** A GPU cai sob carga contínua de 100% (sem limite de quadros), e a Unity no D3D12 não se recupera. A queda sem TDR e o reinício segundos depois apontam para o hardware (energia ou temperatura da placa) mais do que para um comando errado do jogo; o jogo era o que mantinha a placa no máximo o tempo todo.

**Correção: `View/Quadros.cs`.** Roda antes da cena (`RuntimeInitializeOnLoadMethod(BeforeSceneLoad)`) e a cada troca de foco (`Application.focusChanged`):

```csharp
QualitySettings.vSyncCount = foco ? 1 : 0;
Application.targetFrameRate = foco ? Monitor() : Fundo;   // Fundo = 30
```

Com foco, vSync na frequência do monitor; o `targetFrameRate` na mesma frequência (`Screen.currentResolution.refreshRateRatio`, 60 se vier menos de 30) só vale se o driver forçar o vSync desligado. Sem foco, 30 quadros (o `runInBackground` continua ligado, para o online). Teste no Play: `vsync=1 target=120 hz=119,998`.

**Se voltar a acontecer.** Confira se o PC ainda responde (som, Num Lock, Steam), veja o `Player.log` (`%USERPROFILE%\AppData\LocalLow\ZulksGames\AutoramaMania\`) atrás de `887a0005`, e registre temperatura e consumo da placa com o Afterburner ou o HWiNFO até a queda. Para separar o D3D12 do hardware, rode o build com `-force-d3d11`.

**DirectX 11 primeiro (Windows).** O som e o Discord continuavam na tela preta: o PC não trava, só a GPU cai. Para separar o D3D12 da Unity do hardware, o Windows passou a usar a lista fixa `Direct3D11, Direct3D12` (Player Settings > Other Settings > Graphics APIs for Windows, sem "Auto"; no `ProjectSettings.asset`, `WindowsStandaloneSupport`, `m_APIs: 0200000012000000`). O D3D12 fica só de reserva, se o D3D11 não abrir. O Editor também passa a usar o D3D11 depois de reaberto. Para voltar ao D3D12 num teste, abra o build com `-force-d3d12`. Se a tela preta continuar no D3D11, o problema é da placa (temperatura da memória GDDR6X, a "GPU Memory Junction Temperature" do HWiNFO), não da Unity.

**Gravador da placa: `ferramentas/gpu-log.ps1`.** Chama o `nvidia-smi` (vem com o driver) a cada segundo e escreve uma linha em `%USERPROFILE%\autorama-gpu-log\gpu-<data>.csv`, abrindo e fechando o arquivo a cada linha, para não perder nada se a placa cair. Grava temperatura do chip, consumo e limite, clocks, ventoinha, uso, memória usada, estado (P0–P8), os motivos de corte de clock (térmico, energia, `hw_slowdown`) e se o jogo ou o Editor está aberto. A temperatura da memória sai `N/A`: nas GeForce o `nvidia-smi` não a lê, só o HWiNFO. Teste: 4 linhas em 4 s, placa a 33 °C e 25 W parada.

```powershell
powershell -ExecutionPolicy Bypass -File ferramentas\gpu-log.ps1
```

## 110. Versão celular (branch `mobile`)

Plano completo em `docs/MOBILE.md`. Tudo passa por `Plataforma.Mobile` (`Core/Plataforma.cs`: `Application.isMobilePlatform`, ou `PlayerPrefs` `autorama.mobile = 1` para testar no Editor). No PC nada muda.

- **Sem online:** `OnlineBoot` sai antes (a Steam não liga, então `EloBoard`, `TrackRatings` e `DesafioBoard` ficam `Available = false`); o menu inicial esconde Online, Desafios e Sair.
- **Um jogador:** na corrida livre, marcar "Jogador" num carro põe os outros em robô (`SetSlotAi`), e `DrawRaceSetup` corrige um save com mais de um. No campeonato, `ChampProblem` recusa mais de um piloto gente. A tela dividida nunca liga (precisa de 2 humanos).
- **Em pé:** `BuilderPanel.Awake` troca o `PanelSettings` por uma cópia com referência 430 × 932 casando a largura (o asset não muda); a raiz ganha `.mobile` e o painel vira uma gaveta embaixo (46% da altura, `Construtor.uss`). `SideWidth` vale 0 no celular; `FrameTrack` passa a altura da gaveta para `TopDownCamera.Frame(rect, 0, bottomPixels)`, que sobe a pista para a parte livre. Player: retrato fixo, IL2CPP, ARM64.
- **Online no celular:** a opção Online volta ao menu inicial (os Desafios não, porque são da Steam). No celular a Steam fica sempre desligada (`OnlineBoot` desliga o toggle) e o jogo usa o servidor `OnlineClient.ProductionServer` (seção 23.7). O botão "+ Jogador 2 neste computador" some. O campo do servidor fica nas Opções, que no celular não mostram a parte de teclas e rede, então vale o padrão.
- **Build Android:** menu **Autorama > Build Android (APK)** ou `script eval 'return Autorama.Editor.BuildAndroid.Run();'` gera `Builds/Android/AutoramaMania.apk` (APK de teste assinado com a chave de depuração; `/Builds/` fica fora do git). Pacote `com.zulksgames.autoramamania`. Se o módulo Android foi instalado com a Unity aberta, reabra o Editor: sem isso o build diz "Success", mas o APK não sai ("Build target 'Android' not supported" no log). O `SteamBuildPostprocessor` não copia o `steam_appid.txt` no Android nem no iOS.
- **Gatilho por toque:** a barra ACELERAR é analógica (`uiGas`, `TouchGas`): a posição do dedo na largura, com 8% de zona morta em cada ponta (`TouchDead 0.08`). Turbo e Recolocar ficam lado a lado embaixo dela, com 56 px de altura. O marcador da meia não aparece (o dedo já dosa, e o marcador de 20 px roubava o toque), e o rótulo mostra o que o dedo pede ("ACELERAR · 60%"; 0% solto), atualizado em `TouchGas` e ao soltar. Na carreira, sem o gatilho de dois estágios ou sem o controle da Dona Célia (seção 104), qualquer toque na barra vale 100% e o rótulo fica só "ACELERAR" (`TouchDose`). Teste (`script eval`, 1080×2340): dedo em 0,6 → `GasLevel` 0,6 e rótulo "ACELERAR · 60%"; marcador escondido na tela. A trava da carreira não foi conferida no Play.
- **Construtor por toque:** `BuilderInput` usa `Pointer.current` (mouse ou dedo); com dois dedos (`TopDownCamera.TwoFingers`) a mesa move e a pinça dá zoom (na corrida, a pinça é o zoom da câmera que segue).
- **Enquadramento:** `TopDownCamera.Frame(rect, 0, bottom, top)` reserva em cima as ferramentas e o selo (`TopPixels`) e embaixo a gaveta aberta, a paleta + 60 ou, na corrida e na carreira, 300 px de painel (`BottomPixels`); folga de 0,6 nas laterais e divide pelo `distanceScale` (o `Apply` multiplica).
- **Corrida:** só o controle do jogador (`pads` dos robôs escondidos a cada quadro, porque a largada marca os robôs depois de desenhar), sem medidores, sem minimapa; volta e narração no canto de cima à esquerda, fichas abaixo (top 150). `KeyText` devolve "" (sem nome de tecla).
- **Carreira:** telas cheias em 94% da largura; o cartão da prova e o construtor com restrições viram gaveta embaixo; saldo abaixo da barra (top 70).
- **Sem teclas na tela:** `Plataforma.SemTecla` tira "(Enter)", "(Esc)", "(Tab)", "(G · Esc)", "(Ctrl+Z)"… de todo texto criado por `Btn` e `Text`; "P continua." some da pausa; a cena do enredo diz "Toque para continuar".
- **Pausa no toque:** botão "II" no cabeçalho do controle (`pad-pause`, só no `.mobile`); o topo da corrida (`race-top`: volta, pausa e resultado) vai para a frente das fichas.
- **Gaveta:** entrar em Corrida ou Campeonato abre a gaveta sozinha. **Opções:** sem teclas dos jogadores, sem jogo online e sem a lista de atalhos (montados fora da tela). **Peças e garagem:** as linhas quebram (botão embaixo do texto); o selo de moedas some com a loja ou a garagem abertas. **Mapa da carreira:** 18% de folga em cada lado para os nomes das provas.
- Teste (Editor, 1080 × 2340 com `PlayModeWindow.SetCustomRenderingResolution`, passo a passo com `EditorApplication.Step`): menu, construtor com e sem gaveta (clube-2, pista de 4), corrida livre e mapa da carreira com o cartão. Depois: painel do campeonato inteiro, opções, peças, garagem, cena do enredo, prova da carreira com objetivos e pausa. Falta: aparelho de verdade, a tela de resultado e o tutorial (o módulo Android da Unity 6000.3.6f1 não está instalado).

### 110.1 Telas no celular: cada coisa no seu lugar

Estudo tela a tela em `docs/estudo-ui-mobile.html` (importância P0–P3 de cada elemento e a ordem de aplicar). O print de partida era o layout de PC numa janela em pé: para ver o celular no Editor, `autorama.mobile = 1` ou o Device Simulator. Primeira leva (só posições, referência 430 de largura):

| O quê | Antes | Agora | Onde |
|---|---|---|---|
| Menu de câmera | top 10, em cima do banner esticado | some no celular; a câmera vai para o controle (110.2); o menu do PC perde "Tela dividida" e "Seguir" no celular | `RaceController` |
| Objetivos da carreira | top 110, mesmo lugar do chip de moedas | top 106 à direita; o chip na prova vai para top 64, left 8 | `.mobile .k-obj`, `CoinTick` |
| Barra do desafio na corrida | left 16, bottom 16, em cima do gatilho | faixa de uma linha em bottom 8 (left 8, right 64), sem a lista de voltas; texto só da bateria, sem "sem tempo ainda" | `.mobile .d-racebar`, `RaceController.Desafio` |
| Tela do desafio | cartão 330 + placar ≥ 380 lado a lado (724) | em coluna, painel 96% | `.mobile .d-cols/.d-card/.d-board/.d-panel` |
| Aviso de prêmio | 300 no canto | largura toda, top 64 | `.mobile .d-notif` |
| Tabela do campeonato | 34 por etapa, sem encolher | 24, encolhe | `.mobile .st-cell` |
| Tabela de resultado | min-width 380 | 0 | `.mobile .res-table` |

Teste: recompila sem erro; o PC não muda (tudo atrás de `.mobile` ou `Plataforma.Mobile`).

### 110.2 HUD da corrida em faixas

- **Topo:** à esquerda, só a ficha do jogador (`MobileHud`: posição e diferença para o da frente; as dos robôs somem; só robôs na pista, fica a torre), em top 6, left 8, 132 de largura. No meio, o relógio (`.race-clock-big` 22). À direita, a pausa `mPause` (`.m-pause`, 48×40), visível com o HUD e fora do fim da prova; saiu do controle.
- **Faixa de evento:** o banner e a narração seguem no `.race-top`, abaixo do relógio.
- **Base (controle):** o nome do jogador some (`.mobile .pad-name`); no lugar entra o botão `pad-cam` ("Câmera: X"), que passa para a próxima câmera a cada toque (`CycleCam`, 1 → 2 → 3 → 4 → 1). A distância da câmera fica só no PC. Recolocar só aparece fora da pista, e o turbo ocupa a linha. Derrapagem ≥ 0,6 acende a borda do gatilho em vermelho (`.gas--slip`), no lugar das barras.
- Texto novo: `Câmera: <b>{0}</b>` nas cinco tabelas.

Teste: recompila sem erro; PC igual (tudo atrás de `Plataforma.Mobile` ou `.mobile`, menos `.m-pause`/`.pad-cam`, que só existem no celular).


### 110.3 Câmera do construtor no toque: girar e inclinar a 3D

Antes, dois dedos só moviam e davam zoom; a 3D ficava presa em 52°, de frente (no PC isso é o botão direito). Agora, na 3D (`TopDownCamera.TouchInput`):

| Gesto | O quê |
|---|---|
| dois dedos arrastando juntos | move a vista (o ponto entre os dedos fica embaixo deles) |
| pinça | zoom (`distance`, 4 a 300) |
| girar os dois dedos | gira a vista em volta do ponto entre os dedos (`yaw`; anti-horário na tela, a mesa gira junto) |
| dois dedos para cima ou para baixo, juntos e em pé | inclinação (`pitch`, 18° a 85°; para cima deita a vista, como o botão direito no PC) |

O gesto se decide quando um dedo anda `GestureStart` (1,2% da altura da tela): **inclinar** se os dois andaram na vertical (|dy| > 2|dx|), no mesmo sentido e sem abrir nem fechar; senão, **livre** (mover, zoom e girar juntos, como no Google Maps). Até decidir, a 3D fica parada. O giro só começa depois de `TwistStart` 12° contados desde o começo do gesto, e gira só o que passou disso (sem pulo): a pinça com o dedo torto não gira a vista. Inclinar: `TiltPerScreen` 150° por altura de tela (num celular de 2340 px, um terço da tela ≈ 50°). Na vista de cima nada mudou (mover e pinça; ela não gira).

Teste (Play, toque simulado por `InputSystem.QueueStateEvent` num `Touchscreen` de teste, `TouchInput` chamado à mão): 3D de 52°; dois dedos 150 px para cima → `pitch` 45,9 e `yaw` 0; girar 30° → `yaw` 18 (30 − 12), `pitch` igual; pinça abrindo com 8° de giro → `distance` 81,6 → 53,7 e `yaw` igual; arrastar para o lado → nem gira nem inclina; de cima, girar 30° → `yaw` igual, pinça → `size` 23,8 → 11,9. O `Touchscreen` de teste foi tirado depois (senão vira o `Pointer.current` do Editor).

## 111. Desafios semanais sem a Steam (servidor)

Os desafios da seção 107 também funcionam sem a Steam: no celular e no PC com a Steam desligada nas Opções (`DesafioServidor.Ativo`: `Plataforma.Mobile` ou `autorama.online.steam = 0`). O servidor é o mesmo Node do online (`servidor/`), no mesmo endereço (`wss://x` vira `https://x`). Os mundos não se misturam: na Steam o placar é o da Steam; sem ela, o do servidor.

**O que entra no lugar da Steam:**

| Steam (seção 107) | Servidor |
|---|---|
| `SteamBoot.MyId`, `PersonaName` | conta anônima: `POST /api/conta` devolve `id` (56 bits, cabe no `ulong`) e `segredo` (16 bytes em hex; o servidor guarda só o SHA-256), gravados em `conta.json`. O nome é o do online (`autorama.online.nome`); sem ele, "Piloto NNNN", que vira o nome do online. Trocou o nome do online, o próximo Desafio leva para o servidor (`/api/nome`). |
| `SteamUtils.GetServerRealTime` | `GET /api/hora`; `Desafios.Agora` usa `DesafioServidor.Agora()` (relógio do aparelho + a diferença lida). |
| placar da pista (`KeepBest`) + fantasma na Steam Cloud | `POST /api/volta` (tempo, os mesmos `details` assinados de `PackPista`, fantasma GZip em base64, até 160 KB). Grava só se for melhor ou, com o mesmo tempo, se antes não tinha fantasma. Responde `mudou` e a posição (o "sobe para Nº"). Um envio por segundo por conta: o jogo põe os envios numa fila de 1,1 s (`DesafioServidor.Tick`). |
| leitura do placar (top 10 + `GlobalAroundUser`) | `POST /api/placar` (top `ate` e a minha linha, com nomes). O jogo confere a assinatura e a volta mínima como na Steam (`DeSrv`). |
| placar geral enviado pelo jogo + conferência cruzada | o servidor calcula o geral dos 7 placares de pista (`POST /api/geral` com os 7 nomes de placar, `''` no dia sem pista), com a mesma conta de `Desafios.Pontos`. O jogo não manda o geral (`EnviarGeral` só esquece o cache) e não precisa conferir os 7 tempos. |
| `UGCDownload` do fantasma | `POST /api/fantasma`; o jogo confere com `Bate` e guarda no mesmo cache. |
| amigos | não há: a aba Amigos fica desligada (`DesafioBoard.TemAmigos`). |
| histórico e prêmio | o mesmo `AtualizarHistorico`/`Premios`, com o top 20 do geral do servidor. |

`DesafioBoard` continua sendo a única porta da tela: `Srv` (sem Steam e `Ativo`) desvia cada função para `Online/DesafioServidor.cs`; `Available` vale com a conta pronta; `MeuId` e `MeuNome` trocam `SteamBoot` na tela. A conta é criada ao entrar no modo Desafio (`DesafioServidor.Garantir`), e a tela redesenha quando ela chega (`DesafioServidor.Version`). Sem rede, aparece "sem conexão com o servidor: tempos só neste aparelho"; as voltas ficam com `enviado = false` e o `Pendentes` manda depois. Sem conta, a tela tenta de novo a cada 20 s (`DesafioServidor.Garantir` no relógio da tela, `Repetir`); quando a conta chega, o `Pendentes` roda de novo. O placar sem conta diz "Sem conexão com o servidor…" (ou "conectando ao servidor…"); "Sem a Steam…" só quando o servidor não está ativo. Endereço vazio nas Opções vale o servidor de verdade (`OnlineClient.ProductionServer`), também no Editor: o placar é um só, e o servidor local só escrevendo o endereço. (O `ServidorDesafioTest` antigo deixava o endereço vazio ao restaurar as Opções, porque `GetString(k, null)` devolve `""`; agora usa `HasKey`, e sorteia a semana falsa entre 2001 e 2019, porque o Postgres guarda as rodadas anteriores.) No celular a opção Desafios voltou ao menu inicial.

**Servidor** (`servidor/desafios.js`, `servidor/banco.js`): rotas em `/api/` no mesmo HTTP do WebSocket. Limites: 10 contas novas por hora por endereço, corpo até 256 KB, nome até 20 caracteres, placar no formato `desafio-AAAAWNN-D-...`. O banco é Postgres com `DATABASE_URL` (tabelas `contas` e `voltas`, criadas no início) e, sem ele, memória, com `DATA_FILE` gravando um JSON a cada 5 s (para testes e para rodar no PC).

**No Render:** o Web Service grátis apaga o disco quando reinicia ou dorme; por isso o Postgres grátis `autorama-banco` (Virgínia, 1 GB). **O Postgres grátis do Render expira em 30 dias** (este, em 4 de janeiro de 2027): depois disso, plano pago ou outro banco (o `DATABASE_URL` aceita qualquer Postgres). A variável `DATABASE_URL` do `autorama-servidor` recebe a *Internal Database URL* do banco.

**Testes:**
- `cd servidor && npm test`: além dos 36 do online, 12 dos desafios (`teste-desafios.js`, o 12º é a página da seção 111.1): hora; conta com nome limpo e id de 56 bits; envio recusa segredo errado, placar, tempo e detalhes inválidos; melhor volta e posição; reenvio igual anexa o fantasma; um envio por segundo; placar com top, nomes, detalhes e a minha linha; geral (média, quem correu mais na frente, arredondamento igual ao do C#); troca de nome; limite de contas por endereço; `DATA_FILE` guarda tudo para o próximo início.
- `Editor/ServidorDesafioTest.cs`, contra o servidor local (`PORT=8099 DATA_FILE=… node servidor.js`; `script eval 'Autorama.ServidorDesafioTest.Run("ws://127.0.0.1:8099"); …'` e ler `Last` até sair do "rodando"), numa semana falsa (2020W02), guardando e devolvendo conta, carteira, histórico e Opções. Os 19 passos passaram: sem conta o placar não está disponível; conta criada e hora; envio de volta e fantasma com "sobe para 1º"; placar com a minha linha válida, com fantasma e nome; download do fantasma como de outro piloto; aba Amigos vazia; geral com o tempo da pista; histórico da semana fechada; prêmio de 5000 pago uma vez só.
- Tela (Play, modo celular, 1080 × 2340, servidor local): Desafios abre em pé, cria a conta "Piloto NNNN" e mostra a semana.
- Contra o Render (`wss://autorama-servidor.onrender.com`, branch `mobile`): os 19 passos do `ServidorDesafioTest` passaram pela internet, primeiro em memória (commit `9956812`) e depois com o Postgres `autorama-banco` ligado pela `DATABASE_URL` (o log do início diz `desafios: Postgres`).
- O `DesafioTeste` (57) dá 1 falha que não vem daqui: "o pacote publicado ganha da reserva" usa a semana 2026W48, que já fechou.

### 111.1 A página dos desafios no servidor

`https://autorama-servidor.onrender.com/desafios` (a raiz `/` leva para lá): a semana atual com as 7 pistas, o top 5 de cada pista aberta, o placar geral (top 20, pistas corridas e média), as próximas semanas (fechadas) e o resultado final da semana passada. É a vitrine do GitHub Pages (`autorama-desafios/index.html`, mesmo CSS), mas montada no servidor e com os tempos **do servidor, ao vivo**: só de quem joga sem a Steam (celular, PC com a Steam desligada). Os tempos da Steam continuam na vitrine do GitHub (`placares.json`, Action a cada 20 min).

- `servidor/site.js` (`criarSite`): lê `pagina.json` do GitHub Pages (o mesmo que o **Publicar** grava, com o nome dos placares de cada pista) a cada 10 min; se falhar, tenta de novo em 1 min e usa o último lido. Os SVGs das pistas vêm direto do GitHub Pages. A página pronta fica 30 s em cache e se recarrega sozinha a cada 5 min (`meta refresh`), sem JavaScript.
- A semana e o dia saem da hora do servidor (`isoWeek`; o dia abre à meia-noite UTC, como no jogo). Dia ainda fechado: desenho borrado, "abre em …" e sem placar.
- Os placares usam as mesmas funções das rotas (`desafios.tabela` e `desafios.tabelaGeral`, em `desafios.js`). Todo nome passa por `esc`.

**Teste** (`teste-desafios.js`, com um `pagina.json` falso por `buscarPagina`): `/` responde 302 para `/desafios`; nome da pista escapado; SVG do GitHub Pages; top da pista com nome e tempo (`5,000 s`); sexta marcada como hoje e sábado fechado sem placar; geral `3/7` e média `6,000 s`; a segunda visita não relê o `pagina.json`. Local com o `pagina.json` de verdade (2026W49): as 7 pistas com os desenhos, sábado e domingo fechados, "nenhum tempo ainda".

## 112. Build do iOS sem a Steam

O asmdef do Steamworks.NET (pacote git `com.rlabrecque.steamworks.net`) não inclui o iOS, e os arquivos dele se desligam sozinhos (`DISABLESTEAMWORKS`) fora de Windows, Linux, macOS e Android. No iOS o namespace `Steamworks` não existe, e todo código nosso que o usa precisa ficar de fora. No Android ele compila: a biblioteca nativa falta, mas o celular nunca liga a Steam (`OnlineBoot` sai antes, seção 110).

O que fica atrás de `#if !UNITY_IOS`:

| Arquivo | No iOS |
|---|---|
| `SteamBoot.cs` | versão vazia: `Ready` sempre falso, `PersonaName` "", `Id` 0, `Init` devolve falso com o erro "Não deu para carregar a biblioteca da Steam: iOS". `Id` (ulong) é novo nas duas versões: é o `MyId.m_SteamID`, para quem não pode ver `CSteamID` |
| `EloBoard.cs`, `TrackRatings.cs` | o arquivo inteiro troca por uma versão vazia, com a mesma API pública (`Available` falso, `Line` "", `Get` devolve um `Info` vazio) |
| `SteamBackend.cs`, `SteamLoopback.cs` | não existem |
| `SteamLobbyClient.cs` | virou `partial`: `Tag`, `MaxMembers` e `NewCode()` ficam fora do `#if` (o `SteamTransport` e o `FakeLobbyBackend` usam); o resto, com `SteamLobbyInfo` e `SteamMember`, some |
| `SteamTransport.cs` | compila igual; só `BackendFactory` devolve `null`, `Prepare` recusa com o `SteamBoot.Error` e `Shutdown` usa `b?.` |
| `DesafioBoard.cs` | fica só o caminho do servidor (seção 111): leitura, conferência do geral, envio, fantasma pela Steam Cloud, nomes da Steam e a fila de jobs saem; `Linha.ugc` some e `TemFantasma` é só o `srvFantasma`; `Tick` só chama `DesafioServidor.Tick` |
| `Core/Desafios.cs` | `Agora` não lê `SteamUtils.GetServerRealTime` |
| `Editor/SteamSpacewarTest.cs`, `SteamDesafioTest.cs`, `SteamTransportTest.cs` | `#if UNITY_EDITOR && !UNITY_IOS` (com o alvo iOS ativo o Editor também perde o Steamworks) |

Código novo que use `Steamworks` fica dentro de `Online/Steam/` e atrás de `#if !UNITY_IOS`, com uma versão vazia se alguém de fora chama.

**Teste** (sem o módulo do iOS neste PC): compilar os scripts do player com os símbolos do iOS simulados:

```csharp
var s = new ScriptCompilationSettings { target = BuildTarget.Android, group = BuildTargetGroup.Android,
    extraScriptingDefines = new[] { "UNITY_IOS", "DISABLESTEAMWORKS" } };
PlayerBuildInterface.CompilePlayerScripts(s, pasta);
```

Resultado: `Assembly-CSharp.dll` compila; não tem `SteamBackend` nem `SteamLoopback`, mas tem `TrackRatings`, a versão vazia; o `com.rlabrecque.steamworks.net.dll` sai vazio (4 KB, sem `SteamAPI`). O Editor no alvo Android continua sem erro.

**Rodar no iPhone sem a conta paga:** com o módulo *iOS Build Support*, o build gera o projeto Xcode (dá para gerar no Windows). No Mac, abra o `Unity-iPhone.xcodeproj` e, em Signing, escolha o Personal Team do Apple ID grátis, com um Bundle ID único. No iPhone, ligue o Modo de Desenvolvedor. A assinatura grátis vence em 7 dias, e aí é só rodar pelo Xcode de novo.

## 113. Login do Play Games (Android)

O jogador entra sozinho com a conta do Google Play Games ao abrir o jogo, e a conta do servidor (seção 111) passa a ser presa a ele: o mesmo id e o mesmo progresso em qualquer aparelho, e o nome do placar é o apelido do Play Games.

**Fluxo**
1. `Online/PlayGamesLogin.cs` (`RuntimeInitializeOnLoadMethod`): `PlayGamesPlatform.Activate()` e `Authenticate`. Com sucesso, `RequestServerSideAccess(false, code => …)`.
2. `DesafioServidor.EntrarGoogle(code)` manda `POST /api/google { code, id, segredo }` (id e segredo da conta anônima do aparelho, se houver), grava a conta devolvida em `conta.json` e põe o nome no `autorama.online.nome`.
3. `servidor/desafios.js` (`google`): troca o código no Google (`oauth2.googleapis.com/token`, depois `games/v1/players/me`) e recebe `playerId` e `displayName`. O jogo nunca diz quem é: o servidor só confia no que o Google responde.
   - Já existe conta com esse `playerId`: é ela.
   - Não existe e o aparelho mandou uma conta anônima ainda sem Google: ela vira a do Google (o progresso fica).
   - Senão, conta nova.
   - Cada entrada troca o segredo (o outro aparelho entra de novo pelo Google) e põe o nome do Google.
4. Banco: coluna `contas.google` (única), `contaGoogle`, `ligarGoogle`, `novoSegredo` em `banco.js` (memória e Postgres; o Postgres cria a coluna sozinho).

**Ligar**
- Plugin instalado: `GooglePlayGamesPlugin-2.3.0.unitypackage` (release oficial no GitHub), em `Assets/GooglePlayGames`, `Assets/ExternalDependencyManager` (EDM4U 1.2.182) e `Assets/Plugins/Android/GooglePlayGamesManifest.androidlib`. `PLAY_GAMES` está nos símbolos do Android. Os scripts do player Android compilam com ele (`PlayerBuildInterface.CompilePlayerScripts`). Antes do build: **Assets › External Dependency Manager › Android Resolver › Resolve** (baixa o `play-services-games-v2`).
- Play Console: o app, o Play Games Services, uma credencial Android (pacote + SHA-1 da chave de assinatura) e uma "Aplicativo da Web". No plugin (Window › Google Play Games › Setup › Android), os recursos do Play Console e o id da credencial web.
- No Render: `GOOGLE_CLIENT_ID` e `GOOGLE_CLIENT_SECRET` da credencial web. Sem eles, `/api/google` responde 503 (`sem-google`) e o jogo segue anônimo.

**Teste** (`npm test`, `teste-desafios.js`, Google falso): sem as variáveis, 503; código falso, 401; a conta anônima com uma volta vira a do Google e o segredo antigo para de valer; outro aparelho entra na mesma conta e o placar mostra o nome novo; conta presa a um Google não troca de dono; jogador novo ganha conta nova. O cliente recompila sem `PLAY_GAMES`; o caminho com o plugin ainda não rodou num aparelho.
