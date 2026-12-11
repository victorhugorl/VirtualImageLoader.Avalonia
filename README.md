# VirtualImageLoader.Avalonia — Guia Completo (do Zero ao Avançado)

Carregamento assíncrono de imagens para **AvaloniaUI**, feito do zero para:
- **Não vazar memória RAM** (limite real de bytes em RAM + descarte imediato via `Dispose()`).
- **Gastar o mínimo possível de memória** (decodifica a imagem já no tamanho que aparece na tela, em vez de carregar fotos 4K inteiras na RAM).
- **Funcionar perfeitamente em listas virtualizadas** (`ListBox`, `ItemsRepeater`, grids com milhares de itens).
- **Suportar vários formatos** (PNG, JPEG, **WebP**, GIF, BMP, ICO, **SVG** e qualquer formato novo que você quiser adicionar).

---

## Índice

1. [Por que essa biblioteca existe (em português claro)](#1-por-que-essa-biblioteca-existe)
2. [Instalação e configuração inicial (3 passos)](#2-instalação-e-configuração-inicial)
3. [Como usar no XAML (os 3 jeitos)](#3-como-usar-no-xaml-os-3-jeitos)
   - [Jeito 1: `<vil:VirtualImage>` (Recomendado)](#jeito-1-controle-vilvirtualimage-recomendado)
   - [Jeito 2: `<Image>` normal com `VirtualImageLoader`](#jeito-2-no-image-normal-do-avalonia)
   - [Jeito 3: `<ImageBrush>` para fundos com `VirtualImageBrushLoader`](#jeito-3-no-imagebrush-para-fundos)
4. [Listas gigantes e Virtualização (como usar sem travar)](#4-listas-gigantes-e-virtualização)
5. [Configurando Cache em RAM, Disco, WebP e SVG](#5-configurando-cache-em-ram-disco-webp-e-svg)
6. [Pré-carregamento em segundo plano (`ImagePrefetcher`)](#6-pré-carregamento-em-segundo-plano-imageprefetcher)
7. [Como adicionar suporte a novos formatos de imagem](#7-como-adicionar-suporte-a-novos-formatos-de-imagem)
8. [Como adicionar novas fontes de imagem (ex: banco de dados, ZIP)](#8-como-adicionar-novas-fontes-de-imagem)
9. [Tabela de Referência Rápida (`VirtualImage`)](#9-tabela-de-referência-rápida)
10. [Erros comuns e dicas práticas](#10-erros-comuns-e-dicas-práticas)

---

## 1. Por que essa biblioteca existe?

Quando você carrega uma foto de `4000 × 3000` pixels na tela em um card de `150 × 150`:
- Se não reduzir na decodificação, o Avalonia/Skia aloca **48 MB de RAM** para um quadradinho de `150 px`. Em 100 itens, isso vira **4,8 GB de RAM**.
- Se o cache em memória não tiver limite, toda foto que você abriu um dia fica presa na RAM até o aplicativo fechar.
- Se você rolar uma lista rápido demais, downloads antigos continuam baixando e decodificando coisas que nem estão mais na tela.

O **VirtualImageLoader.Avalonia** resolve tudo isso automaticamente:
1. **Reduz a imagem na hora da decodificação**: um card `150 × 150` gasta ~**90 KB** em vez de **48 MB**.
2. **Cache com teto de memória**: por padrão, o cache guarda no máximo **64 MB** e **256 imagens** (e expira em **5 minutos** sem uso). Quando algo sai do cache e ninguém está exibindo na tela, o `Dispose()` é chamado na hora para devolver a memória ao sistema.
3. **Virtualização real**: se o item saiu da área visível da tela, ele libera o bitmap da RAM; quando você rola de volta, ele recarrega. Se você rolar rápido e cancelar tudo, até o download HTTP em andamento é abortado.

---

## 2. Instalação e configuração inicial

### Passo 1: Adicione as referências no seu `.csproj`
Se você estiver usando os projetos desta solution diretamente:
- **Obrigatório**: `VirtualImageLoader.Avalonia`
- **Opcional (se quiser carregar `.svg`)**: `VirtualImageLoader.Avalonia.Svg`

```xml
<ItemGroup>
  <ProjectReference Include="..\VirtualImageLoader.Avalonia\VirtualImageLoader.Avalonia.csproj" />
  <!-- Opcional: adicione esta linha se for usar imagens SVG -->
  <ProjectReference Include="..\VirtualImageLoader.Avalonia.Svg\VirtualImageLoader.Avalonia.Svg.csproj" />
</ItemGroup>
```

### Passo 2: (Opcional) Ative o indicador de carregamento no `App.axaml`
Se quiser que o `<vil:VirtualImage>` mostre automaticamente uma barra de carregamento (`ProgressBar`) enquanto `IsLoading` for `true`, adicione esta linha dentro de `<Application.Styles>` no seu `App.axaml`:

```xml
<Application xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             x:Class="SeuApp.App">
  <Application.Styles>
    <FluentTheme />
    <!-- Opcional: adiciona o ProgressBar padrão durante carregamento -->
    <StyleInclude Source="avares://VirtualImageLoader.Avalonia/VirtualImage.axaml" />
  </Application.Styles>
</Application>
```

> **Dica:** Mesmo se você **não** colocar esse `<StyleInclude>`, o `VirtualImage` continua funcionando e desenhando imagens, placeholders e fallbacks normalmente — apenas não mostra o `ProgressBar` padrão.

### Passo 3: (Opcional, mas recomendado) Configure o pipeline no `App.axaml.cs`
Se você não configurar nada, a biblioteca já vem pronta com cache em RAM limitado a **64 MB**, **WebP/PNG/JPEG/GIF/BMP/ICO** ligados e suporte a URLs, arquivos locais e assets.

Se quiser **SVG**, **cache em disco** ou **mudar o limite de RAM**, configure no `OnFrameworkInitializationCompleted()` do `App.axaml.cs`:

```csharp
using System;
using System.IO;
using VirtualImageLoader.Avalonia.Caching;
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Svg; // Só precisa se adicionou VirtualImageLoader.Avalonia.Svg

public override void OnFrameworkInitializationCompleted()
{
    var cacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MeuApp",
        "ImageCache");

    var pipeline = VirtualImagePipelineBuilder.Create()
        .UseMemoryCache(new MemoryCacheOptions
        {
            MaxMemoryBytes = 96L * 1024 * 1024,      // Máximo de 96 MB na RAM
            MaxEntries = 300,                         // Máximo de 300 imagens na RAM
            SlidingExpiration = TimeSpan.FromMinutes(5) // Expira após 5 min sem uso
        })
        .UseDiskCache(new DiskByteCacheOptions
        {
            Directory = cacheDir,
            MaxDiskBytes = 500L * 1024 * 1024,       // Máximo de 500 MB no disco
            MaxAge = TimeSpan.FromDays(7)            // Apaga arquivos com mais de 7 dias
        })
        .UseSvg()                                    // Liga suporte a .svg
        .WithConcurrency(maxConcurrentLoads: 6, maxConcurrentDecodes: 4)
        .Build();

    // Define como padrão global e descarta o padrão antigo com segurança
    VirtualImagePipeline.SetDefault(pipeline, disposePrevious: true);

    base.OnFrameworkInitializationCompleted();
}
```

> **Importante:** Quando o aplicativo estiver fechando, você pode chamar `VirtualImagePipeline.ResetDefault(disposePrevious: true);` para limpar tudo imediatamente.

---

## 3. Como usar no XAML (os 3 jeitos)

Antes de usar em qualquer arquivo `.axaml` (Window, UserControl, Page), adicione o namespace `xmlns:vil` no topo:

```xml
<Window xmlns="https://github.com/avaloniaui"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:vil="clr-namespace:VirtualImageLoader;assembly=VirtualImageLoader.Avalonia"
        x:Class="SeuApp.MainWindow">
```

---

### Jeito 1: Controle `<vil:VirtualImage>` (Recomendado)

É o controle principal da biblioteca. Ele já cuida de tudo: tamanho ideal na RAM, viewport, scroll, bordas arredondadas, placeholder e fallback.

#### Exemplo básico (URL da internet, WebP, SVG, arquivo ou asset)

```xml
<StackPanel Spacing="12">
  <!-- Da internet (PNG, JPEG, WebP, etc.) -->
  <vil:VirtualImage Width="200" Height="200"
                    Stretch="UniformToFill"
                    CornerRadius="12"
                    Source="https://exemplo.com/foto.webp" />

  <!-- SVG da internet ou dos seus Assets (se chamou .UseSvg()) -->
  <vil:VirtualImage Width="64" Height="64"
                    Source="avares://SeuApp/Assets/icone.svg" />

  <!-- Caminho relativo aos Assets do XAML -->
  <vil:VirtualImage Width="120" Height="120"
                    Source="../Assets/avatar.png" />

  <!-- Arquivo no computador do usuário -->
  <vil:VirtualImage Width="120" Height="120"
                    Source="C:\Fotos\capa.jpg" />

  <!-- Imagem inline (data URI) -->
  <vil:VirtualImage Width="48" Height="48"
                    Source="data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' width='48' height='48'%3E%3Ccircle cx='24' cy='24' r='20' fill='orange'/%3E%3C/svg%3E" />
</StackPanel>
```

#### Com imagem de espera (`PlaceholderImage`) e imagem de erro (`FallbackImage`)

- `PlaceholderImage`: aparece **enquanto está carregando** ou **quando foi liberada por sair da tela**.
- `FallbackImage`: aparece **se o `Source` for nulo/vazio ou se der erro ao baixar/decodificar**.

```xml
<vil:VirtualImage Width="180" Height="180"
                  Source="{Binding FotoUrl}"
                  PlaceholderImage="{StaticResource MeuPlaceholder}"
                  FallbackImage="{StaticResource ImagemErro}" />
```

#### Exibindo mensagem de erro e botão "Tentar novamente"

Você pode usar `State` (`Unloaded`, `DeferredOffscreen`, `Loading`, `Loaded`, `Failed`, `Canceled`) e chamar `Reload()` no code-behind:

```xml
<StackPanel>
  <vil:VirtualImage x:Name="Capa"
                    Width="200" Height="200"
                    Source="{Binding CapaUrl}" />
  <Button Content="Recarregar" Click="OnRecarregarClick" />
</StackPanel>
```

```csharp
private void OnRecarregarClick(object? sender, RoutedEventArgs e)
{
    Capa.Reload();
}
```

---

### Jeito 2: No `<Image>` normal do Avalonia

Se você já usa `<Image>` e não quer trocar a tag para `<vil:VirtualImage>`, use as *attached properties* do `VirtualImageLoader`:

```xml
<Image Width="120" Height="120"
       Stretch="UniformToFill"
       vil:VirtualImageLoader.Source="{Binding AvatarUrl}"
       vil:VirtualImageLoader.DecodeWidth="120"
       vil:VirtualImageLoader.DecodeHeight="120" />
```

> Se você **não** informar `DecodeWidth`/`DecodeHeight`, ele calcula automaticamente usando `Bounds` do `<Image>`.
> Você também pode ler `vil:VirtualImageLoader.IsLoading` para mostrar um spinner próprio!

---

### Jeito 3: No `<ImageBrush>` (para fundos)

Para usar uma imagem assíncrona como `Background` de um `Border`, `Panel`, etc.:

```xml
<Border Width="300" Height="160" CornerRadius="16">
  <Border.Background>
    <ImageBrush Stretch="UniformToFill"
                vil:VirtualImageBrushLoader.Source="{Binding BannerUrl}"
                vil:VirtualImageBrushLoader.DecodeWidth="300"
                vil:VirtualImageBrushLoader.FallbackImage="{StaticResource BannerPadrao}" />
  </Border.Background>
</Border>
```

> **Dica de memória para `ImageBrush`:** Como o `ImageBrush` do Avalonia não tem evento de "saiu da tela", a biblioteca libera a imagem automaticamente quando o `ImageBrush` for coletado pelo GC ou quando o `Source` mudar. Se quiser liberar na hora manualmente (ex.: ao fechar uma aba pesada), chame:
> ```csharp
> VirtualImageBrushLoader.Release(meuImageBrush);
> ```

---

## 4. Listas gigantes e Virtualização

Este é o cenário onde o `VirtualImage` brilha. Imagine uma lista/grade com **5.000 capas de filmes**:

```xml
<ListBox ItemsSource="{Binding Filmes}">
  <ListBox.ItemsPanel>
    <ItemsPanelTemplate>
      <VirtualizingStackPanel />
    </ItemsPanelTemplate>
  </ListBox.ItemsPanel>

  <ListBox.ItemTemplate>
    <DataTemplate>
      <StackPanel Orientation="Horizontal" Spacing="12" Margin="8">
        <vil:VirtualImage Width="96" Height="144"
                          Stretch="UniformToFill"
                          CornerRadius="8"
                          Source="{Binding CapaUrl}"
                          AutoDecodeSize="True"
                          DebounceDelay="0:0:0.035"
                          LoadOnlyWhenInViewport="True"
                          ViewportPreloadMargin="120"
                          ReleaseWhenOffscreen="True" />
        <TextBlock Text="{Binding Titulo}" VerticalAlignment="Center" />
      </StackPanel>
    </DataTemplate>
  </ListBox.ItemTemplate>
</ListBox>
```

### O que cada propriedade faz nessa lista?

1. **`AutoDecodeSize="True"`** (padrão): olha o tamanho `96 × 144` multiplicado pelo DPI da tela (ex: 1.5x = `144 × 216`, arredondado para múltiplos de `32 px` = `160 × 224`) e decodifica **já nesse tamanho pequeno**, economizando até **95%+ de RAM**.
2. **`DebounceDelay="0:0:0.035"`** (35 ms, padrão): se o usuário arrastar a barra de rolagem passando por 300 filmes em meio segundo, os 290 itens intermediários **nem chegam a fazer requisição HTTP**.
3. **`LoadOnlyWhenInViewport="True"`** (padrão): só baixa/decodifica quando o item estiver visível na tela (ou dentro da margem de pré-carregamento).
4. **`ViewportPreloadMargin="120"`** (padrão): começa a carregar itens que estão até `120` pixels antes de entrarem na tela (com prioridade `Normal`), enquanto os que já estão visíveis carregam com prioridade `High` na frente!
5. **`ReleaseWhenOffscreen="True"`** (padrão): quando um item rola para fora da tela (e da margem), o `VirtualImage` solta o bitmap na hora (`State = DeferredOffscreen`) e mostra o `PlaceholderImage`. Se o usuário rolar de volta, ele recarrega instantaneamente do cache em RAM/disco.

> **Quando desativar `ReleaseWhenOffscreen`?**
> Se você tiver uma tela pequena com poucas imagens fixas que não podem piscar ao alternar visibilidade, coloque `ReleaseWhenOffscreen="False" LoadOnlyWhenInViewport="False"`.

---

## 5. Configurando Cache em RAM, Disco, WebP e SVG

### Como o cache em RAM funciona
Você configura com `MemoryCacheOptions`:

```csharp
new MemoryCacheOptions
{
    MaxMemoryBytes = 64L * 1024 * 1024,       // Teto em bytes (padrão: 64 MB)
    MaxEntries = 256,                          // Teto de itens (padrão: 256)
    SlidingExpiration = TimeSpan.FromMinutes(5), // Remove se ficar 5 min sem ser acessado
    AbsoluteExpiration = TimeSpan.FromHours(1)   // Tempo máximo absoluto (padrão: null)
}
```

- Se quiser **sem cache em RAM** (cada controle possui seu próprio bitmap e destrói ao fechar): use `.DisableMemoryCache()`.
- Se quiser liberar memória manualmente (ex.: ao minimizar a janela ou trocar de página pesada):
  ```csharp
  // Libera 50% dos itens menos usados recentemente
  ((VirtualImagePipeline)VirtualImagePipeline.Default).TrimMemory(0.5);

  // Ou limpa tudo que não está visível na tela agora
  ((VirtualImagePipeline)VirtualImagePipeline.Default).ClearMemory();
  ```

### Como o WebP funciona
O formato **WebP** (`image/webp`, `.webp` ou header `RIFF....WEBP`) **já funciona nativamente** sem instalar nada extra — tanto em `AvaloniaRasterDecoder` quanto com downsampling (`DecodeWidth`/`AutoDecodeSize`).

### Como o SVG funciona
Adicione a referência ao projeto `VirtualImageLoader.Avalonia.Svg` e chame `.UseSvg()` no builder:

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .UseSvg(defaultDimension: 256) // tamanho usado se o SVG não informar width/height nem o controle tiver tamanho
    .Build();

VirtualImagePipeline.SetDefault(pipeline);
```

O `SvgImageFormatDecoder` lê o `.svg` (por extensão `.svg`, `Content-Type: image/svg+xml` ou pelo próprio conteúdo `<svg` / `<?xml`), rasteriza vetorialmente **exatamente** no tamanho `DecodeWidth × DecodeHeight` do controle e devolve um `WriteableBitmap` com `Dispose()` garantido.

---

## 6. Pré-carregamento em segundo plano (`ImagePrefetcher`)

Se quiser baixar e aquecer o cache antes mesmo de o usuário rolar a tela (por exemplo, as próximas 10 imagens de um carrossel ou galeria):

```csharp
using VirtualImageLoader.Avalonia.Pipeline;
using VirtualImageLoader.Avalonia.Virtualization;

// Crie uma vez (ex: no ViewModel ou serviço)
var prefetcher = new ImagePrefetcher(VirtualImagePipeline.Default);

// Pré-carregue em prioridade Low (nunca atrapalha o que já está visível na tela!)
await prefetcher.PrefetchRangeAsync(
    proximasUrls,
    decodeWidth: 160,
    decodeHeight: 160);

// Se o usuário mudou de página, cancele o que estava na fila:
prefetcher.CancelAll();

// Ao descartar a ViewModel/serviço:
prefetcher.Dispose();
```

O `ImagePrefetcher` descarta a handle logo após carregar, deixando o item guardado apenas no cache LRU/disco respeitando os limites de RAM.

---

## 7. Como adicionar suporte a novos formatos de imagem

A biblioteca usa a interface `IImageFormatDecoder`. Você pode criar decoders para **AVIF**, **GIF animado**, **PSD**, **QOI**, etc., em 3 passos:

### Passo 1: Crie uma classe implementando `IImageFormatDecoder`

```csharp
using System.Threading.Tasks;
using Avalonia;
using VirtualImageLoader.Avalonia.Formats;

public sealed class MeuFormatoDecoder : IImageFormatDecoder
{
    // Nome único do formato
    public string FormatId => "meu-formato";

    // Prioridade: quanto maior, antes é testado (SVG usa 200, Raster padrão usa 0)
    public int Priority => 250;

    // Decide se este decoder aceita o arquivo olhando os primeiros 512 bytes, extensão ou Content-Type
    public bool CanDecode(ImageFormatProbe probe)
    {
        return probe.HasExtension(".xyz")
            || probe.HasContentType("image/x-xyz")
            || probe.Header.StartsWith("XYZ1"u8);
    }

    // Decodifica o Stream (já posicionado no início e seekable) em um Avalonia IImage
    public async Task<DecodedImageResult> DecodeAsync(ImageDecodeContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();

        // Leia context.Stream respeitando context.TargetWidth / context.TargetHeight
        // e crie seu Avalonia Bitmap, WriteableBitmap ou IImage customizado:
        var bitmap = await MeuParser.DecodificarAsync(
            context.Stream,
            context.TargetWidth,
            context.TargetHeight,
            context.CancellationToken);

        var pixels = bitmap.PixelSize;
        var bytesEstimados = (long)pixels.Width * pixels.Height * 4L;

        return new DecodedImageResult(bitmap, pixels, bytesEstimados, FormatId);
    }
}
```

### Passo 2: Registre no builder

```csharp
var pipeline = VirtualImagePipelineBuilder.Create()
    .UseSvg()
    .AddFormatDecoder(new MeuFormatoDecoder())
    .Build();

VirtualImagePipeline.SetDefault(pipeline);
```

Pronto! Qualquer `<vil:VirtualImage>`, `<Image>` ou `<ImageBrush>` que apontar para um arquivo `.xyz` (ou que começar com os bytes `XYZ1`, mesmo sem extensão na URL!) vai usar seu decoder automaticamente e passar pelo mesmo sistema de cache, limite de RAM e `Dispose()` automático.

> **Dica:** Se você quiser passar uma dica explícita de formato no XAML quando a URL não tiver extensão nem header claro, use `FormatHint`:
> ```xml
> <vil:VirtualImage Source="https://api.site.com/img/999" FormatHint=".xyz" />
> ```

---

## 8. Como adicionar novas fontes de imagem

Quer carregar imagens de um **arquivo `.zip`**, **banco SQLite** ou **API com autenticação própria**? Implemente `ISourceProvider`:

```csharp
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VirtualImageLoader.Avalonia.Sources;

public sealed class BancoDeDadosSourceProvider : ISourceProvider
{
    // Menor valor roda primeiro (DataUri=50, LocalFile=100, Storage=200, Asset=300, Http=1000)
    public int Order => 10;

    public async ValueTask<ImageSourceStream?> OpenAsync(
        ImageFetchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!request.Source.StartsWith("db://"))
            return null; // Deixa o próximo provider tentar

        var id = request.Source.Substring("db://".Length);
        Stream stream = await MeuBanco.AbrirStreamImagemAsync(id, cancellationToken);

        return new ImageSourceStream(
            stream,
            contentType: "image/webp",
            isCacheableNetworkSource: false);
    }
}
```

Registre com `.AddSourceProvider(new BancoDeDadosSourceProvider())` no `VirtualImagePipelineBuilder`.

---

## 9. Tabela de Referência Rápida

### Propriedades do `<vil:VirtualImage>`

| Propriedade | Tipo | Padrão | Para que serve |
|---|---|---|---|
| `Source` | `string?` | `null` | URL (`http`/`https`), caminho de arquivo, `avares://`, caminho relativo ou `data:` URI |
| `Pipeline` | `IImageLoaderService?` | `null` | Pipeline customizado só para este controle (se `null`, usa `VirtualImagePipeline.Default`) |
| `PlaceholderImage` | `IImage?` | `null` | Imagem exibida enquanto carrega ou enquanto está fora da tela (`DeferredOffscreen`) |
| `FallbackImage` | `IImage?` | `null` | Imagem exibida quando `Source` é vazio ou o carregamento falha |
| `Stretch` | `Stretch` | `Uniform` | Como ajustar a imagem ao espaço (`None`, `Fill`, `Uniform`, `UniformToFill`) |
| `StretchDirection` | `StretchDirection` | `Both` | Direção do redimensionamento (`UpOnly`, `DownOnly`, `Both`) |
| `CornerRadius` | `CornerRadius` | `0` | Arredondamento das bordas da imagem |
| `AutoDecodeSize` | `bool` | `true` | Calcula automaticamente o tamanho em pixels para economizar RAM |
| `DecodeWidth` / `DecodeHeight` | `int?` | `null` | Força largura/altura máxima de decodificação em pixels |
| `DecodeSizeStep` | `int` | `32` | Arredonda o `AutoDecodeSize` para múltiplos deste valor (evita re-decodificar por 1 px) |
| `DebounceDelay` | `TimeSpan` | `35 ms` | Espera antes de iniciar o carregamento (pula itens em scroll rápido) |
| `LoadOnlyWhenInViewport` | `bool` | `true` | Só inicia carregamento quando estiver dentro do viewport + margem |
| `ViewportPreloadMargin` | `double` | `120.0` | Margem extra (em DIPs) ao redor da área visível para pré-carregar antes de aparecer |
| `ReleaseWhenOffscreen` | `bool` | `true` | Libera a handle/bitmap quando sai da área visível + margem |
| `Priority` | `ImageLoadPriority?` | `null` | Força prioridade (`Low`, `Normal`, `High`); se `null`, define automaticamente |
| `FormatHint` | `string?` | `null` | Dica explícita de extensão ou MIME type (ex: `".webp"`, `"image/svg+xml"`) |
| `IsLoading` *(somente leitura)* | `bool` | `false` | `true` enquanto está baixando/decodificando |
| `State` *(somente leitura)* | `ImageLoadState` | `Unloaded` | Estado atual (`Unloaded`, `DeferredOffscreen`, `Loading`, `Loaded`, `Failed`, `Canceled`) |
| `Failure` *(somente leitura)* | `Exception?` | `null` | Exceção capturada se `State == Failed` |
| `CurrentImage` *(somente leitura)* | `IImage?` | `null` | A imagem carregada atualmente |

---

## 10. Erros comuns e dicas práticas

1. **Minha imagem `.svg` não carrega (fica `State == Failed`)**:
   - Verifique se você referenciou `VirtualImageLoader.Avalonia.Svg` **e** chamou `.UseSvg()` no `VirtualImagePipelineBuilder` antes de chamar `VirtualImagePipeline.SetDefault(...)`.
2. **Minha imagem está ocupando muita RAM**:
   - Confirme que `AutoDecodeSize="True"` está ativo (ou defina `DecodeWidth` manualmente) **e** que o controle `<vil:VirtualImage>` tem `Width`/`Height` ou tamanho definido pelo layout. Se o controle não tiver tamanho nenhum, o decoder abre na resolução original.
3. **Troquei o pipeline global e quero ter certeza que o antigo foi limpo**:
   - Sempre use `VirtualImagePipeline.SetDefault(novoPipeline, disposePrevious: true);` (o padrão já é `true`).
4. **Uso `Avalonia` com `HttpClient` customizado (headers, token, timeout)**:
   - Passe seu `HttpClient` no builder:
     ```csharp
     var pipeline = VirtualImagePipelineBuilder.Create()
         .UseHttpClient(meuHttpClient, disposeWithPipeline: false)
         .Build();
     ```
5. **Como rodar os testes do projeto**:
   ```bash
   dotnet test
   ```
