# Tito (tito-windows)

App WPF para Windows (.NET Framework 4.8). Dono: Chris (responder em português, frases simples).

## Regras
- Tito é o AGENTE DO PC. A central (repo `central-painel`) só recebe eventos e reage; não pôr tela nem configuração do Tito na central.
- Ligação com a central é opcional: `Dados\ponte.txt` (linha 1 endereço, linha 2 chave). Detalhes no README.
- Custo zero. Sem segredos no repositório (chaves ficam em `Dados\`, fora do git).
- Bug: provar a causa antes de mexer e dizer o que foi e o que não foi confirmado.

## Build e teste (Windows, na raiz)
- `powershell -NoProfile -File .\Compilar.ps1`
- `powershell -NoProfile -File .\scripts\Test.ps1` (roda `--test` e exige `PASS:`)
- Visual/telas: `scripts\Laboratorio.ps1`. Pacote: `scripts\Package.ps1 -SkipBuild`.
- O CI (`.github/workflows/build.yml`) compila e testa em Windows.

## Fluxo
Branch `claude/...` → PR → CI verde → merge squash → apagar a branch. Sem force-push em branch alheia.
Atualizar o vault Obsidian (nota `20 Projetos/Tito/Tito - Hub.md`) ao fim.
