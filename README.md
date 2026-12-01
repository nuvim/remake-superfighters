# Superfighters Remake — C# (.NET 8 + Raylib-cs + LiteNetLib)

Remake fiel **1:1** do clássico **Superfighters (Flash 2011)** em **C# (.NET 8.0)**, projetado para jogar com amigos (**Local 1v1**, **LAN**, **Radmin VPN** ou **IP Direto**), fácil de modificar via pasta `mods/`, com física **Box2DFlash 2.0 1:1**, simulação determinística a **24 Hz** com render interpolado a **60–144 FPS**, e telemetria integrada de bugs (**`F9`**).

---

## Como Jogar Agora

### Opção 1 — Executável Portátil (para mandar para seus amigos — não precisa instalar .NET!)
1. Rode `.\scripts\verify-v01.ps1` (ou use a pasta já gerada `publish\Superfighters-v0.1-win-x64\`).
2. Compacte a pasta `publish\Superfighters-v0.1-win-x64\` e envie para seus amigos.
3. Basta abrir **`Superfighters.exe`**!

### Opção 2 — Rodar direto do código-fonte
```powershell
.\run.ps1
```

---

## Como Jogar Multiplayer (Radmin VPN / LAN / IP Direto)

1. **Radmin VPN:** Conecte você e seus amigos na mesma rede do Radmin VPN.
2. **Quem vai criar a sala (Host):**
   - Abra `Superfighters.exe` → clique em **`3. CRIAR SALA (Host LAN / Radmin VPN)`**.
   - O Lobby mostra automaticamente seu IP `[RADMIN] 26.x.x.x:7777` e seu IP `[LAN]`.
   - Escolha personagem, time e limite de rounds. Quando todos entrarem, clique em **`INICIAR PARTIDA`**.
3. **Quem vai entrar (Amigos):**
   - Abra `Superfighters.exe` → clique em **`4. ENTRAR NA SALA (LAN / Radmin / IP)`**.
   - A sala aparece **automaticamente** na lista (descoberta UDP na porta `7778` para LAN e Radmin VPN) — basta clicar nela!
   - Se preferir, digite o IP do amigo (ex.: `26.10.20.30` ou `26.10.20.30:7777`) na caixa **Conexão Direta** e clique em **`CONECTAR`**.

### Servidor Dedicado Opcional (Headless)
```powershell
.\publish\Superfighters-v0.1-win-x64\Superfighters.Server.exe --port 7777 --map storage --rounds 5 --name "Sala dos Amigos"
```

---

## Controles

| Ação | Player 1 (e Online) | Player 2 (Local 1v1) |
|---|---|---|
| Mover | `A` / `D` | `←` / `→` |
| Mirar / Escada | `W` / `S` | `↑` / `↓` |
| Pular / Walljump | `Espaço` | `Right Shift` / `Enter` |
| Correr (Sprint) | `Left Shift` | `Right Ctrl` |
| Agachar / Rolar / Mergulhar (`Dive`) | `S` (2x `S` desce plataforma `CLOUD`) | `↓` |
| Melee / Combo 1-2-3 / Chute Aéreo / **Defletir Bala** | `F` | `Num1` ou `J` |
| Atirar *(segure para mirar, solte para atirar)* | `G` | `Num2` ou `K` |
| Arremessar Granada / Molotov | `H` | `Num3` ou `L` |
| Pegar Arma | `E` | `Num5` ou `U` |
| Largar Arma | `Q` | `Num4` ou `O` |
| Usar Powerup (Slowmo / Cura) | `R` | `Num6` ou `P` |

- **Gamepads (Controles USB/Xbox):** Suporte automático para Controle 1 e Controle 2.
- **Modo Prática / Sandbox:** `TAB` alterna entre todas as 18 armas/itens, `B` spawna barril explosivo, `C` spawna caixa.

---

## Telemetria & Marcador de Bug (`F9`)

Enquanto você testa e joga, o jogo grava eventos estruturados em `logs/` sem afetar o FPS:
- **`F1`**: Liga/desliga overlay de hitboxes Box2D + painel live de FPS, Ping/RTT e `AnomalyWatchdog`.
- **`F2`**: Alterna câmera dinâmica (`Cam.as`) vs visão do mapa inteiro.
- **`F9` (Marcador de Bug)**: Sentiu qualquer bug de colisão, tiro, física ou rede? Aperte **`F9`**! Ele salva automaticamente:
  1. Dump completo dos **últimos 120 ticks (5 segundos)** em `logs/session_*.jsonl`.
  2. Screenshot com hitboxes ativadas em `logs/bug_<timestamp>.png`.
  3. Mini-replay determinístico em `logs/repro_<timestamp>.sfrep` (reproduzível 100% em teste `xUnit`).
- Ao fechar o jogo, um resumo legível é gerado em **`logs/latest_summary.md`**.

---

## Como Criar Mods (`mods/`)

O conteúdo oficial vive em `content/base/` exatamente no mesmo formato dos mods! Para criar um mod (alterar dano de arma, criar arma nova ou novo mapa):

1. Crie uma pasta em `mods/meu-mod/` com `mod.json`:
```json
{
  "Id": "meu-mod",
  "Name": "Meu Mod Custom",
  "Version": "1.0.0",
  "Author": "Seu Nome",
  "LoadOrder": 100
}
```
2. Para sobrescrever ou adicionar armas, crie `mods/meu-mod/weapons/weapons.json` seguindo o esquema de `content/base/weapons/weapons.json`.
3. O `ModLoader` carrega automaticamente `content/base/` → `mods/*` em ordem e calcula o `ContentHash` (SHA-256) validado no multiplayer.

---

## Rodar a Bateria Completa de Testes Automatizados

```powershell
.\scripts\verify-v01.ps1
```

Valida automaticamente todas as **5 camadas**:
1. **Paridade Oráculo Flash** (`HitMask2D` 798.000 pontos + cenários golden cinemáticos)
2. **Box2DFlash 2.0 & Determinismo Bit-a-Bit** (2.000 ticks idênticos entre 2 simulações)
3. **Combate & Todas as 18 Armas/Itens** (8 armas de fogo, 4 melee + deflexão de bala, granada, molotov, 4 powerups, explosões em cadeia, fogo/rolar e ciclo de rounds)
4. **Soak/Fuzz + Watchdog** (5.200 ticks com 4 lutadores no `Storage` — 0 erros críticos)
5. **Multiplayer UDP Real (`LiteNetLib` 4 clientes c/ 100ms + 2% perda), `ModLoader` e `Superfighters.exe --smoke-test`** (474 sprites, 71 sons, 120 frames, `F9`, e verificação do build portátil `win-x64` fora do repositório).
