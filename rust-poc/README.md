# rust-poc: prova de conceito da Fase 14

Estudo completo: [`docs/ESTUDO-RUST.md`](../docs/ESTUDO-RUST.md). Esta pasta **não faz parte do app** e não muda o código C#.

| Pasta | O que é |
|---|---|
| `core/` | Porte do `RegistryTweak` (backup com tipo, existência e chave criada; desfazer exato; simulação) e do parser do `powercfg` |
| `ui-egui/` | Janela mínima com o medidor da pontuação em egui (eframe) |
| `ui-slint/` | A mesma janela em Slint |
| `baseline-wpf/` | A mesma janela em WPF, para comparar com a tecnologia atual |
| `bench/medir.ps1` | Mede abertura (janela visível), memória e encerra só o processo que abriu |

O valor do medidor é **de demonstração** (72, ou o número passado na linha de comando). Nada é lido do sistema.

## Requisitos

Rust estável com o alvo `x86_64-pc-windows-msvc` (rustup) e Visual Studio Build Tools com C++ (MSVC + Windows SDK).
A janela WPF precisa do .NET 8 SDK.

## Rodar

```powershell
cargo test -p gueibs_core
```

```powershell
cargo build --release -p gauge_egui -p gauge_slint
```

```powershell
dotnet build baseline-wpf -c Release
```

Medir (no PowerShell, dentro de `rust-poc`):

```powershell
. .\bench\medir.ps1; Measure-Window -Exe .\target\release\gauge_slint.exe -Runs 5
```

## Testes no registro real

`core/tests/registro_real_hkcu.rs` só escreve em `HKCU\Software\GueibsOptimizer-RustPoc-Teste-<id único>` (uma chave por
teste, porque os testes rodam em paralelo) e apaga essa chave no fim, mesmo se o teste falhar (guarda com `Drop`). É a mesma regra dos testes xUnit do app.

## Licenças das dependências

`windows-registry`, `serde`, `serde_json`, `egui`/`eframe`: MIT ou Apache-2.0.
`slint`: GPL-3.0-only, Slint Royalty-free 2.0 ou Slint Software 3.0. A PoC não é distribuída; para um app publicado,
ver a seção 14.6 do estudo.
