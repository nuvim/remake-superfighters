# Superfighters Remake — Plano Mestre em C# (.NET 8)

> **Status:** MARCO v0.1 CONCLUÍDO & VERIFICADO (`verify-v01.ps1` EXIT 0 — 42/42 testes em Release, `--smoke-test` 474 sprites / 71 sons / 0 erros, build portátil `win-x64` validada fora do repositório). Branch `feat/csharp-remake`.
> **Project Type:** PC / Desktop 2D Action Multiplayer Game (**C# / .NET 8 + Raylib-cs + LiteNetLib + Box2DFlash 2.0 1:1**)
> **Ground Truth:** 442 classes ActionScript 3 + 5.149 assets em `decompiled/` (5.591 arquivos intocados) + `reference/superfighters.swf` + Oráculo em `tests/golden/`
> **Estratégia de Entrega:** **Vertical Slice v0.1 primeiro** (Mapa `Storage` 100% fiel + física Box2DFlash 2.0 + combate completo + 18 armas/itens + **Telemetria/Watchdog de bugs** + **Bateria de Testes Automatizados em 5 camadas** + **Multiplayer Local / Radmin VPN / IP Direto**) → **v0.2** (7 mapas restantes + IA Bots/PathGrid + Modos Stage/Survival/Challenges/Tutorial + Menus completos) → **v0.3** (Auto-sync de mods no Lobby + Editor de Mapas visual).

---

## 1. Decisões Aprovadas (Travadas)

| Decisão | Escolha Aprovada | Motivo |
|---|---|---|
| **Branch & Faxina** | Branch `feat/csharp-remake` + limpeza completa (`decompiled/` 100% intocado) | Repositório reduziu de ~326 MB para ~109 MB, mantendo `main` intacta no Git como histórico. |
| **Linguagem & Engine** | **C# (.NET 8.0) + `Raylib-cs`** | `.NET 8.0.426 SDK` já instalado; tradução AS3 → C# quase 1:1; carrega PNG/WAV/OGG/JSON direto da pasta (perfeito para mods); executável portátil `--self-contained`. |
| **Física 2D** | **Port 1:1 do `Box2DFlash 2.0`** (`Code/Box2D/`) + `HitMask2D` unificado | Mesmo peso de caixas/barris, `filter.isCloud`, juntas e determinismo entre máquinas; calibrado contra 798.000 pontos do Flash Oracle. |
| **Tick & Render** | Simulação fixa a **24 Hz** (`MainTimeline.as:19`, `m_timeStep = 1/(30/slowmo)`, `m_iterations = 20`) + Render a **60–144 FPS** com interpolação | Fidelidade exata ao timing original do SWF + baixíssimo tráfego de rede no multiplayer + fluidez visual moderna. |
| **Rede / Multiplayer** | **`LiteNetLib` (UDP)** — Servidor Autoritativo embutido no Host (Listen Server) + `Superfighters.Server` dedicado | Descoberta automática de salas na LAN e **Radmin VPN**, conexão direta por `IP:Porta`, caixas/fogo/explosões 100% sincronizados. |
| **Telemetria & QA** | **Logs estruturados JSONL + `AnomalyWatchdog` + Marcador `F9` + 5 camadas de testes automatizados** | Detecta bugs de colisão, tiro, física e rede automaticamente antes da entrega e permite diagnóstico exato quando você testar jogando. |
| **Ordem de Entrega** | **Vertical Slice v0.1** primeiro (`Storage` + Combate Completo + Multiplayer), depois **v0.2** e **v0.3** | Entregar uma versão real jogável com amigos o mais cedo possível sem perder rigor 1:1. |

---

## 2. Pipeline Exato do Jogo Original (Ground Truth)

De `MainTimeline.as:19` (`800×600`, `24 FPS`) e `GameMain.as:846-912`, cada tick lógico de `GameSimulation.Step()` executa estes **14 sistemas na ordem exata**:

1. `Slowmo.Update()`
2. `World.Step(1.0 / (30.0 / slowmo), 20)` (**Box2DFlash 2.0**)
3. `Shake.Update(slowmo)`
4. `WeaponSpawn.Update(slowmo)`
5. `PlayersKeeper.Update(slowmo)` (Jogadores + IA Bot + PathGrid)
6. `ProjectilesUpdater.Update(slowmo)` (Balas, foguetes, penetração por material, deflexão)
7. `Fires.Update(slowmo)` (Propagação de fogo em objetos e jogadores)
8. `Explosions.Update(slowmo)` (Ondas de choque, dano e impulso radial)
9. `Deconstructer.Update()` (Quebra de caixas/cadeiras/mesas/vidros/barris em fragmentos)
10. `Portals.Update()` (Portais de teleporte de cenário)
11. `Cam.Update(camSpeed)` (Câmera dinâmica com zoom multi-jogador)
12. `Maps.Update(slowmo)` (Elevadores, esmagadores, ondas de Survival, eventos de mapa)
13. `BasicOverlays.Update()` (HUD, barras, contagem regressiva, placar)
14. `Sounds.Update(slowmo)` (Áudio com pitch/velocidade em slowmo)

---

## 3. Estrutura da Solução .NET 8

```text
remake-superfighters/
├── superfighters-csharp-remake.md        # Único plano mestre ativo
├── README.md
├── Superfighters.sln                     # Solution .NET 8
├── run.ps1                               # Atalho usando o .NET 8 SDK local (%LOCALAPPDATA%\Microsoft\dotnet)
├── scripts/
│   └── verify-v01.ps1                    # Portão automático: build + todas as 5 camadas de teste + smoke test
│
├── decompiled/                           # [INTOCÁVEL] 442 classes AS3 + 5.149 assets originais
├── reference/
│   └── superfighters.swf                 # SWF original para o Oráculo
├── tools/
│   ├── ffdec/                            # JPEXS FFDec CLI
│   ├── extract/                          # swf.xml, build-sprite-db.mjs, gen-map.mjs
│   └── oracle/                           # make_oracle.py, run_oracle.py, parse_oracle.py, compare_hitmaps.py
│
├── content/base/                         # Dados oficiais gerados do Flash (mesmo formato dos mods!)
│   ├── mod.json                          # "base-superfighters" v1.0.0
│   ├── maps/                             # storage.json (+ 7 mapas na v0.2)
│   ├── weapons/                          # weapons.json (18 armas/itens de Weapons.as)
│   ├── characters/                       # characters.json + sprite_database.json
│   ├── materials/                        # materials.json + premade_objects.json
│   └── sounds/                           # sounds.json (74 sons)
│
├── mods/                                 # Mods do usuário (sobrescrevem/estendem content/base/)
├── logs/                                 # [gitignored] Telemetria JSONL, summaries, screenshots F9 e replays .sfrep
│
├── src/
│   ├── Superfighters.Physics/            # Port 1:1 Box2DFlash 2.0 (Code/Box2D/) + HitMask2D
│   ├── Superfighters.Content/            # Schemas JSON + ModLoader (base + mods/ + validação)
│   ├── Superfighters.Core/               # Simulação 100% HEADLESS e determinística a 24 Hz
│   │   ├── Simulation/                   # GameSimulation (14 passos), MatchRules, TickRng
│   │   ├── Players/                      # Player (partial: Movement/Collision/Combat/BotAI), PlayerState, PlayerAnimation
│   │   ├── Combat/                       # Weapons, WeaponSpawn, ProjectilesUpdater, Explosions, Fires, Deconstructer
│   │   ├── Stage/                        # MapRuntime, MapPremadeItems, Portals, Slowmo, Shake
│   │   ├── Snapshots/                    # InputFrame, DeltaSnapshot, NetEvents (serialização binária compacta)
│   │   └── Telemetry/                    # TelemetryLogger (JSONL assíncrono), AnomalyWatchdog, RingBuffer, ReplayRecorder
│   ├── Superfighters.Net/                # LiteNetLib UDP: HostServer, GameClient, LanDiscovery (Radmin VPN/LAN)
│   ├── Superfighters.Client/             # Executável Raylib-cs (Render matrizes Flash, Áudio, Input, Câmera, UI/Lobby, F9 Bug Marker)
│   ├── Superfighters.Server/             # Executável opcional de servidor dedicado headless
│   └── Superfighters.Tools/              # CLI C# para gerar/validar content/base/ a partir de decompiled/
│
└── tests/
    ├── golden/                           # Hitmaps (world/cloud/ladder) e traces do Flash Oracle
    └── Superfighters.Tests/              # xUnit: 5 camadas de testes (Oracle, Box2D/Determinismo, Combate, Soak/Fuzz, Net/Mods)
```

---

## 4. Telemetria em Tempo Real & Watchdog de Anomalias (Observabilidade para Testes Reais)

Para que eu consiga **enxergar exatamente o que aconteceu** enquanto você joga e testa (bugs de colisão, tiro atravessando alvo/parede, travamento em escada, dessincronia na rede, sprite/som faltando), o jogo terá telemetria nativa de baixíssimo impacto:

### 4.1 Saídas na pasta `logs/` (gitignored)
- `logs/session_YYYYMMDD_HHMMSS.jsonl` — Eventos estruturados em JSON Lines gravados por writer assíncrono (zero stutter na thread de render).
- `logs/latest_summary.md` — Relatório automático gerado ao fechar o jogo com totais de FPS, ping/packet loss, tiros/hits, anomalias detectadas e marcadores `F9` (basta me dizer *"analisa meus logs"*).
- `logs/bug_<timestamp>.png` + `logs/repro_<timestamp>.sfrep` — Capturados sob demanda quando você aperta **`F9`**.

### 4.2 Categorias de Eventos Registrados
| Categoria | Eventos capturados |
|---|---|
| `collision` / `movement` | Transições `onGround`, subida/descida de escada e rampa, entrada/saída de `CLOUD`, colisão lateral com parede/caixa, teleporte em portal. |
| `combat` / `projectile` | Cada disparo (`weapon`, `origin`, `dir`, `spread`, `ammo`), impacto em jogador/objeto/parede (`material`, `damage`, `penetration`, `deflected`), melee swing vs hit/miss, dano recebido, morte. |
| `physics` | Quebra de caixas/barris, explosões radiais, propagação/extinção de fogo, forças/impulsos acima do limiar. |
| `client` | `missing_sprite`, `missing_sound`, quedas de FPS (`frame_ms > 33ms`), exceções capturadas. |
| `network` | Conexão/desconexão, RTT/ping, packet loss, tamanho do `DeltaSnapshot`, reconciliação/desync de tick, descoberta LAN/Radmin VPN. |

### 4.3 `AnomalyWatchdog` Automático (Detecta Bugs Sozinho!)
Roda acoplado tanto durante o jogo real quanto nos testes automatizados e emite alertas `severity: "WARN" | "ERROR"`:
- **`NAN_GUARD`**: Qualquer `NaN`/`Infinity` em posição/velocidade de jogador, projétil ou corpo Box2D.
- **`STAIR_JITTER`**: Alternância rápida `onGround` `true ↔ false` (> 3 vezes em 10 ticks) andando em solo/rampa.
- **`PLAYER_STUCK`**: Jogador segurando direção livre no plano sem variação de `posX` por > 15 ticks sem bloqueio esperado.
- **`TUNNELING_TELEPORT`**: Salto brusco de posição (`> 25 px` em 1 tick) fora de um `Portal` ou `ResetRound`.
- **`PROJECTILE_TUNNEL`**: Projétil atravessou AABB de jogador/parede fina entre `prevPos → currPos` sem registrar hit.
- **`OUT_OF_BOUNDS`**: Jogador ou corpo físico saiu dos limites do mapa sem acionar morte/portal.
- **`NET_DESYNC`**: Divergência relevante entre snapshot autoritativo do Host e estado local.

### 4.4 Botão de Marcador de Bug em Jogo (`F9`)
Sentiu qualquer comportamento estranho jogando? Aperte **`F9`**:
1. Emite evento `USER_BUG_MARKER` no `.jsonl` com dump completo dos **últimos 120 ticks (5 segundos)** do ring buffer (inputs, posições, hitboxes, projéteis, estados Box2D).
2. Salva screenshot automático com overlay de hitboxes em `logs/bug_<timestamp>.png`.
3. Exporta um **mini-replay determinístico** (`logs/repro_<timestamp>.sfrep`) para eu reproduzir o bug exato 100% em um teste headless `xUnit` e provar que foi corrigido!

---

## 5. Bateria de Testes Automatizados em 5 Camadas (Obrigatório Antes da Entrega)

Nenhum marco é entregue "no olhômetro". Antes de entregar a **v0.1**, o script único `scripts/verify-v01.ps1` precisa passar **100% verde** em todas as 5 camadas:

| Camada | Projeto / Comando | O que valida automaticamente |
|---|---|---|
| **1. Paridade Oráculo Flash** | `OracleParityTests` (`xUnit`) | `HitMask2D` contra 798.000 pontos (`hitmap_{world,cloud,ladder}.txt`) + todos os cenários golden (`scenario_*.json`) com erro `< 1e-4` px e flags idênticas. |
| **2. Física Box2D & Determinismo** | `Box2DTests`, `DeterminismTests` (`xUnit`) | Queda/empilhamento de caixas, filtro `isCloud`, juntas, e **determinismo bit-a-bit**: 2 simulações rodando os mesmos inputs por 2.000 ticks devem produzir o mesmo hash final de estado. |
| **3. Combate, 18 Armas & Caos** | `CombatAndWeaponsTests` (`xUnit`) | Testes AAA para todas as 8 armas de fogo, 4 melee (combo 1-2-3 + chute aéreo + **deflexão de bala**), 2 arremessáveis (Granada/Molotov), 4 powerups, penetração por material, explosão em cadeia, fogo + rolar apaga fogo, destruição de caixas e ciclo completo de rounds. |
| **4. Soak / Fuzz Simulation + Watchdog** | `SimulationSoakTests` (`xUnit`) | Roda **5.000+ ticks automatizados** no mapa `Storage` com múltiplos lutadores executando sequências de stress (correr em escadas/rampas, mergulhar em caixas, atirar de todos os ângulos, explodir barris) acoplados ao `AnomalyWatchdog` — **FALHA se ocorrer qualquer crash, `NAN_GUARD`, `OUT_OF_BOUNDS` indevido ou `PROJECTILE_TUNNEL`**. |
| **5. Integração Multiplayer, Mods & Smoke Cliente** | `MultiplayerIntegrationTests`, `ModLoaderTests` + `Superfighters.Client --smoke-test` | (a) `HostServer` + 4 `GameClient` reais em UDP loopback (`LiteNetLib`) com latência simulada (100 ms) + 2% perda jogando 3 rounds completos; (b) `ModLoader` sobrescrevendo e adicionando arma/mapa em `mods/`; (c) Cliente abre em modo `--smoke-test`, carrega todos os 8 personagens, 18 armas, 74 sons e mapa `Storage`, executa 120 frames, grava `logs/latest_summary.md` e exige `0 missing_sprite`, `0 missing_sound`, `0 exceptions`. |

---

## 6. Regras de Ouro do Port (Anti-Bagunça — Inegociáveis)

1. **Portar ≠ Inventar.** Cada método é lido diretamente de `decompiled/scripts/scripts/Code/` e portado com referência `// AS3: Player.as:4551-4626`. Ramo não portado leva `// TODO(AS3 Arquivo.as:LINHA)` explícito.
2. **Oráculo manda na física e cinemática.** `Superfighters.Tests` compara resultados numéricos contra `tests/golden/` (erro `< 1e-4` px). Se falhar, corrige-se o port — nunca o teste.
3. **Separação estrita Core vs Client.** `Superfighters.Physics`, `Superfighters.Content`, `Superfighters.Core` e `Superfighters.Net` **NUNCA** referenciam `Raylib-cs`.
4. **Tudo data-driven.** Nenhum stat de arma, coordenada de mapa ou tabela de personagem hardcoded em C# — tudo gerado para `content/base/` e lido pelo `ModLoader`.
5. **Nada entregue sem passar no portão automático.** Cada fase fecha com `dotnet build` limpo e `dotnet test` 100% verde; a v0.1 só fecha quando `scripts/verify-v01.ps1` passar 100%.

---

# MARCO v0.1 — VERTICAL SLICE JOGÁVEL & MULTIPLAYER (Storage + Combate Completo + Telemetria + Radmin VPN)

> **Definição de Pronto da v0.1:** Você abre `Superfighters.exe`, escolhe personagem, cria sala (ou joga 2 jogadores no mesmo PC), seus amigos entram automaticamente pela lista LAN/**Radmin VPN** ou por IP direto, e jogam partidas completas de vários rounds no mapa **`Storage`** com física 1:1 do Flash, combate completo + 18 armas/powerups, fogo, explosões, destruição de cenário, 74 sons, suporte real a `mods/`, **telemetria JSONL + marcador `F9` ativos** e **100% das 5 camadas de testes automatizados passando**.

### Fase 0 — Faxina & Fundação da Solution .NET 8
- [x] **T0.1** Criar branch `feat/csharp-remake`, resgatar `reference/superfighters.swf`, `tests/golden/` (10 arquivos), `sprite_database.json` e núcleo de `tools/`.
- [x] **T0.2** Apagar protótipos antigos (`superfighters-web/`, `archive/`, `docs/`, planos velhos, scripts descartáveis) mantendo `decompiled/` **100% intocado** (5.591 arquivos).
- [x] **T0.3** Criar `Superfighters.sln` + projetos `Superfighters.Physics`, `Superfighters.Content`, `Superfighters.Core`, `Superfighters.Net`, `Superfighters.Client`, `Superfighters.Server`, `Superfighters.Tools`, `tests/Superfighters.Tests` + `run.ps1` apontando para `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* Estrutura da seção 3 → *OUTPUT:* Solution `.NET 8` com NuGets (`Raylib-cs`, `LiteNetLib`, `xunit`) → *VERIFY:* `dotnet build` e `dotnet test` passam com 0 erros.

### Fase 1 — Pipeline de Conteúdo & `ModLoader` (`Superfighters.Content` + `Superfighters.Tools`)
- [x] **T1.1** Definir schemas JSON limpos em `Superfighters.Content`: `ModManifest`, `MapDef`, `WeaponDef` (firearms/melee/throwables/powerups + `FireSequence`), `CharacterDef`, `SpriteDatabase`, `MaterialDef`, `SoundTableDef` + `ModLoader` (camadas `content/base/` → `mods/*`).
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `Weapons.as`, `Maps.as`, `MapPremadeItems.as`, `MaterialsData.as`, `PlayerCharacter.as`, `Sounds.as` → *OUTPUT:* Models + `ModLoader` → *VERIFY:* `ModLoaderTests` valida base + mod de teste que altera dano da Pistol e adiciona 1 arma nova.
- [x] **T1.2** Implementar `Superfighters.Tools` (extrator C# lendo `decompiled/scripts/scripts/Code/`) para gerar `content/base/`: `maps/storage.json`, `weapons/weapons.json` (18 armas/itens exatos), `characters/characters.json` (8 personagens), `materials/materials.json`, `materials/premade_objects.json`, `sounds/sounds.json` (74 sons).
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `decompiled/` → *OUTPUT:* `content/base/` completo e auditável → *VERIFY:* Teste `xUnit` valida contagens exatas contra o AS3 e existência de todos os assets referenciados em `decompiled/assets/`.

### Fase 2 — Física Box2DFlash 2.0 1:1 & `HitMask2D` (`Superfighters.Physics`)
- [x] **T2.1** Portar mecanicamente os 74 arquivos de `decompiled/scripts/scripts/Code/Box2D/` (`Common`, `Collision`, `Shapes`, `Dynamics`, `Contacts`, `Joints`, incluindo `b2FilterData.isCloud` e `Step(dt, 20)`) para `Superfighters.Physics`.
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `decompiled/scripts/scripts/Code/Box2D/` → *OUTPUT:* `Superfighters.Physics/Box2D/` → *VERIFY:* `Box2DTests` valida queda livre, empilhamento, `isCloud`, juntas e determinismo bit-a-bit.
- [x] **T2.2** Implementar `HitMask2D` (`HitTestWorld`, `HitTestCloud`, `HitTestLadder`, suporte a corpos dinâmicos rotacionados + `IncreaseCorners`) e calibrar contra os 3 hitmaps golden.
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* `tests/golden/hitmap_{world,cloud,ladder}.txt` + `content/base/maps/storage.json` → *OUTPUT:* `HitMask2D.cs` → *VERIFY:* `OracleParityTests` valida paridade >99.9% nos 798.000 pontos (world, cloud, ladder).

### Fase 3 — Loop 24 Hz, Telemetria/Watchdog & Cinemática 1:1 (`Superfighters.Core`)
- [x] **T3.1** Implementar `GameSimulation` (pipeline exato de 14 passos a 24 Hz com `TickRng` determinístico), `MapRuntime` + `MapPremadeItems` + sistema de **Telemetria (`TelemetryLogger` JSONL assíncrono, `AnomalyWatchdog`, `TickRingBuffer` de 120 ticks, `ReplayRecorder`)**.
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `GameMain.as`, `MapPremadeItems.as` → *OUTPUT:* `GameSimulation.cs`, `MapRuntime.cs`, `Telemetry/*` → *VERIFY:* Teste roda 300 ticks headless no `Storage` gravando `.jsonl` válido com 0 anomalias no `AnomalyWatchdog` e replay reproduzindo hash idêntico.
- [x] **T3.2** Portar `PlayerState.as` (1.875 linhas), `PlayerAnimation.as` (644 linhas) e toda a cinemática/colisão de `Player.as` (`WalkCollision`, `CollisionSide`, `CollisionFeet*`, `CanLandInMid`, `MovePlayer`, `UpdateSimpleGroundMovement`, `UpdateGroundMovement`, `UpdateAirMovement`, `PlayerLands`, `StairBounce`, `Jump` variável 4 ticks, `Dive`, `Roll`, `Crouch`, `Ladder`, `JumpDownCloud`, `UpdateDynamicMovement`) emitindo eventos de telemetria de colisão/movimento.
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* `Player.as`, `PlayerState.as`, `PlayerAnimation.as` + `tests/golden/scenario_*.json` → *OUTPUT:* `PlayerState.cs`, `PlayerAnimation.cs`, `Player.Collision.cs`, `Player.Movement.cs` → *VERIFY:* Todos os golden traces (`idle`, `walk_right`, `jump_standing`, `jump_run`, `walk_stair_down`) passam no `OracleParityTests` com erro `< 1e-4` px e flags idênticas.

### Fase 4 — Combate Completo, 18 Armas, Fogo, Explosões e Destruição (`Superfighters.Core`)
- [x] **T4.1** Portar combate corpo a corpo e dano (`Player.Combat.cs`): combo 1-2-3 de socos/espada/machado/machete, chute aéreo, **deflexão de balas**, agarrar/arremessar, impacto de mergulho (`Dive`) em caixas e inimigos, `Stagger`, `Knockdown`, dano de queda/esmagamento, morte e gibs — com logs de telemetria de melee/dano.
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `Player.as` (combate/dano) → *OUTPUT:* `Player.Combat.cs` → *VERIFY:* Testes `xUnit` cobrem combo melee, knockback, deflexão de projétil, dive em caixa e morte.
- [x] **T4.2** Portar arsenal completo (`Weapons`, `WeaponSpawn`, `Projectiles`, `ProjectilesUpdater`): 8 armas de fogo (sequência de disparo, recuo, dispersão, laser da sniper, penetração por `MaterialData`, foguete da bazuca, lança-chamas), 4 melee, 2 arremessáveis (Granada timer 72 ticks + Molotov), 4 powerups (Pills, Medkit, Slowmo 5s/10s), pegar/largar/arremessar arma — com telemetria completa de disparo/hit/penetração e check `PROJECTILE_TUNNEL`.
  - *Agent/Skill:* `game-developer` / `clean-code`, `testing-patterns`
  - *INPUT:* `Weapons.as`, `WeaponSpawn.as`, `Projectiles.as`, `ProjectilesUpdater.as` → *OUTPUT:* `Superfighters.Core/Combat/` → *VERIFY:* `CombatAndWeaponsTests` testa todas as 18 armas/itens.
- [x] **T4.3** Portar `Fires` + `FireNodeData`, `Explosions`, `Deconstructer`, `Portals`, `Slowmo`, `Shake`, regras de round/placar (`PlayersKeeper`, `Scoreboard`) + adicionar **`SimulationSoakTests` (5.000+ ticks com `AnomalyWatchdog`)**.
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* Handlers AS3 correspondentes → *OUTPUT:* Caos físico completo + soak/fuzz suite → *VERIFY:* Reação em cadeia (barril explosivo → fogo → rolar apaga fogo → quebra caixas → vitória de round) e 5.000 ticks de stress passam com 0 erros críticos no Watchdog.

### Fase 5 — Cliente Desktop Jogável, Telemetria `F9` & Smoke Test (`Superfighters.Client`)
- [x] **T5.1** Implementar `FlashSpriteRenderer` lendo `sprite_database.json` + PNGs de `decompiled/assets/` com as matrizes afins exatas do Flash (personagens, armas, caixas/barris, projéteis, fogo, explosões, partículas) + interpolação 60–144 FPS + overlay de debug (`F1` hitboxes/Box2D + painel live de FPS/Ping/Anomalias).
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `sprite_database.json` + `decompiled/assets/` → *OUTPUT:* `FlashSpriteRenderer.cs`, `ParticleRenderer.cs`, `DebugOverlay.cs` → *VERIFY:* 8 personagens alinhados pixel-perfect à hitbox em todas as 55 labels; 0 `missing_sprite`.
- [x] **T5.2** Portar `Cam.as` (câmera dinâmica multi-jogador com zoom suave + screen shake), `AudioManager` (todos os 74 sons + pitch slowmo), `InputManager` (2 jogadores no teclado + gamepads + rebind salvável) e HUD/Scoreboard de partida.
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `Cam.as`, `Sounds.as`, `InputKeyboard.as`, `PlayerBars.as`, `Scoreboard.as` → *OUTPUT:* Cliente 100% jogável localmente → *VERIFY:* Partida local 1v1 no `Storage` roda lisa com som, câmera, armas, explosões e múltiplos rounds.
- [x] **T5.3** Integrar **Marcador de Bug `F9`** (dump de 120 ticks + `logs/bug_<ts>.png` + `logs/repro_<ts>.sfrep`), gerador automático de `logs/latest_summary.md` ao encerrar e modo **`Superfighters.Client --smoke-test`** (carrega 100% dos assets/personagens/sons, roda 120 frames, valida zero assets ausentes e zero exceções).
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* `TelemetryLogger` + `Raylib-cs` → *OUTPUT:* Fluxo completo de observabilidade + smoke test automatizado → *VERIFY:* `Superfighters.Client --smoke-test` sai com código `0` e gera `logs/latest_summary.md` limpo.

### Fase 6 — Multiplayer Real (Local + Radmin VPN / LAN + IP Direto) & Portão Final — **FECHA v0.1!**
- [x] **T6.1** Implementar `Superfighters.Core/Snapshots/` (`InputFrame` bitmask, `DeltaSnapshot` binário + eventos confiáveis) + `Superfighters.Net` (`LiteNetLib`: `HostServer`, `GameClient`, interpolação de snapshots no cliente + telemetria de rede RTT/packet loss/desync).
  - *Agent/Skill:* `game-developer` / `game-development`, `testing-patterns`
  - *INPUT:* `GameSimulation` → *OUTPUT:* Camada de rede autoritativa a 24 Hz → *VERIFY:* `MultiplayerIntegrationTests` conecta 4 clientes ao `HostServer` com latência simulada (100 ms + 2% perda) jogando 3 rounds completos sem desync.
- [x] **T6.2** Implementar `LanDiscovery` (auto-descoberta na rede local e no **Radmin VPN**), UI de Menu Inicial + **Lobby Multiplayer** (Criar Sala, Lista LAN/Radmin, Conectar por IP:Porta, personagem/time, limite de rounds, pronto/iniciar) + `Superfighters.Server` dedicado headless.
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `Superfighters.Net` + `Superfighters.Client/UI/` → *OUTPUT:* Fluxo completo Local / Host / Entrar LAN-Radmin / IP Direto → *VERIFY:* Teste automatizado + 2 instâncias conectadas jogam 3 rounds completos com caixas, fogo, explosões, armas e placar sincronizados.
- [x] **T6.3** Criar script de verificação total **`scripts/verify-v01.ps1`** (executa build Release + todas as 5 camadas de testes + `--smoke-test` + verificação de integridade de `decompiled/`), empacotamento portátil (`dotnet publish -r win-x64 --self-contained`) e guia rápido no `README.md` (Radmin VPN, tecla `F9`/logs e exemplo de mod).
  - *Agent/Skill:* `game-developer` / `verify-changes`
  - *INPUT:* Solução completa v0.1 → *OUTPUT:* `scripts/verify-v01.ps1` passando 100% + release portátil `v0.1` → *VERIFY:* Execução real de `scripts/verify-v01.ps1` com exit code `0` e build portátil testada fora do repo.

---

# MARCO v0.2 — JOGO ORIGINAL 100% COMPLETO (Pós-v0.1)

- [ ] **T8.1 — Todos os outros 7 mapas (`Maps.as`):** Evoluir `Superfighters.Tools` para gerar `tutorial.json`, `rooftops.json`, `police_station.json`, `hazardous.json`, `backstreets.json`, `testing_floor.json`, `survival01.json` + implementar eventos específicos de mapa (elevadores/lifts, esmagadores, lâmpadas penduradas `Rope`, vidros quebráveis `AddGlass`, ondas de `Survival`).
- [ ] **T8.2 — IA Original (`BotState` + `PathGrid`):** Portar `BotState.as`, `PathGrid.as`, `PathNode.as`, `PathBind.as` (3 dificuldades: Easy/Medium/Hard, navegação, busca de armas, esquiva de tiros, rolar pra apagar fogo) — funcionando tanto no Local quanto junto com amigos no Multiplayer!
- [ ] **T8.3 — Todos os Modos & Menus Originais:** Stage Mode (campanha), Survival Mode (ondas + `ScoreboardSurvival`), Challenges (`Challenges.as`), Tutorial, Achievements/SaveState (`SaveState.as`), Opções e seleção visual de mapas/personagens.

---

# MARCO v0.3 — ECOSSISTEMA DE MODS & EDITOR VISUAL (Futuro)

- [ ] **T9.1 — Auto-Sync de Mods no Multiplayer:** Handshake envia hash dos mods ativos do Host; clientes sem o mapa/arma customizada baixam automaticamente para `mods/.cache/` antes de iniciar o round.
- [ ] **T9.2 — Editor de Mapas Visual Embutido (`rlImgui-cs`):** Tela `Map Editor` para desenhar plataformas, rampas, escadas, caixas, barris, portais, spawns de jogadores/armas e salvar `.json` direto em `mods/<meu-mapa>/maps/`.
- [ ] **T9.3 — Modding Avançado & Online sem VPN:** Documentação completa do SDK de mods + suporte opcional a UPnP / Relay leve para jogar pela internet sem precisar abrir porta ou usar Radmin VPN.

---

## Phase X — Checklist Final de Verificação da v0.1 (Executado ANTES da Entrega)

- [x] `scripts/verify-v01.ps1` executado do início ao fim com exit code `0`.
- [x] `dotnet build -c Release` passa com 0 erros em todos os projetos da `Superfighters.sln`.
- [x] **Camada 1 (Oráculo):** `OracleParityTests` verde (HitMask 798k pontos + cenários golden `< 1e-4` px).
- [x] **Camada 2 (Box2D & Determinismo):** `Box2DTests` e `DeterminismTests` (2.000 ticks bit-a-bit) verdes.
- [x] **Camada 3 (Combate & 18 Armas):** `CombatAndWeaponsTests` cobrindo todas as 18 armas/itens, melee/deflexão, fogo, explosões e rounds.
- [x] **Camada 4 (Soak/Fuzz + Watchdog):** `SimulationSoakTests` (5.000+ ticks no `Storage`) passa com `0` erros críticos no `AnomalyWatchdog`.
- [x] **Camada 5 (Rede, Mods & Smoke Cliente):** `MultiplayerIntegrationTests` (4 clientes UDP c/ 100ms + 2% perda), `ModLoaderTests` e `Superfighters.Client --smoke-test` (`0 missing_sprite`, `0 missing_sound`, `0 exceptions`) verdes.
- [x] Telemetria verificada: `logs/session_*.jsonl`, `logs/latest_summary.md` e marcador **`F9`** (dump 120 ticks + screenshot + replay `.sfrep`) testados e funcionais.
- [x] `decompiled/` permanece 100% intocado (`git diff decompiled/` vazio, 5.591 arquivos).
- [x] Build portátil `win-x64 --self-contained` gerada e verificada fora do repositório.
