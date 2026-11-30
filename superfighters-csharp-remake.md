# Superfighters Remake — Plano Mestre em C# (.NET 8)

> **Status:** APROVADO — Branch `feat/csharp-remake` criada e faxina executada. Pronto para `/goal` da **v0.1**.
> **Project Type:** PC / Desktop 2D Action Multiplayer Game (**C# / .NET 8 + Raylib-cs + LiteNetLib + Box2DFlash 2.0 1:1**)
> **Ground Truth:** 442 classes ActionScript 3 + 5.149 assets em `decompiled/` (5.591 arquivos intocados) + `reference/superfighters.swf` + Oráculo em `tests/golden/`
> **Estratégia de Entrega:** **Vertical Slice v0.1 primeiro** (Mapa `Storage` 100% fiel + física Box2DFlash 2.0 + combate completo + todas as 18 armas/itens + **Multiplayer Local / Radmin VPN / IP Direto** jogável com amigos) → **v0.2** (7 mapas restantes + IA Bots/PathGrid + Modos Stage/Survival/Challenges/Tutorial + Menus completos) → **v0.3** (Auto-sync de mods no Lobby + Editor de Mapas visual).

---

## 1. Decisões Aprovadas (Travadas)

| Decisão | Escolha Aprovada | Motivo |
|---|---|---|
| **Branch & Faxina** | Branch `feat/csharp-remake` + limpeza completa (`decompiled/` 100% intocado) | Repositório reduziu de ~326 MB para base enxuta, mantendo `main` intacta no Git como histórico. |
| **Linguagem & Engine** | **C# (.NET 8.0) + `Raylib-cs`** | `.NET 8.0.426 SDK` já instalado; tradução AS3 → C# quase 1:1; carrega PNG/WAV/OGG/JSON direto da pasta (perfeito para mods); executável portátil `--self-contained`. |
| **Física 2D** | **Port 1:1 do `Box2DFlash 2.0`** (`Code/Box2D/`) + `HitMask2D` unificado | Mesmo peso de caixas/barris, `filter.isCloud`, juntas e determinismo entre máquinas; calibrado contra 798.000 pontos do Flash Oracle. |
| **Tick & Render** | Simulação fixa a **24 Hz** (`MainTimeline.as:19`, `m_timeStep = 1/(30/slowmo)`, `m_iterations = 20`) + Render a **60–144 FPS** com interpolação | Fidelidade exata ao timing original do SWF + baixíssimo tráfego de rede no multiplayer + fluidez visual moderna. |
| **Rede / Multiplayer** | **`LiteNetLib` (UDP)** — Servidor Autoritativo embutido no Host (Listen Server) + `Superfighters.Server` dedicado | Descoberta automática de salas na LAN e **Radmin VPN**, conexão direta por `IP:Porta`, caixas/fogo/explosões 100% sincronizados. |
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
│
├── src/
│   ├── Superfighters.Physics/            # Port 1:1 Box2DFlash 2.0 (Code/Box2D/) + HitMask2D
│   ├── Superfighters.Content/            # Schemas JSON + ModLoader (base + mods/ + validação)
│   ├── Superfighters.Core/               # Simulação 100% HEADLESS e determinística a 24 Hz
│   │   ├── Simulation/                   # GameSimulation (14 passos), MatchRules, TickRng
│   │   ├── Players/                      # Player (partial: Movement/Collision/Combat/BotAI), PlayerState, PlayerAnimation
│   │   ├── Combat/                       # Weapons, WeaponSpawn, ProjectilesUpdater, Explosions, Fires, Deconstructer
│   │   ├── Stage/                        # MapRuntime, MapPremadeItems, Portals, Slowmo, Shake
│   │   └── Snapshots/                    # InputFrame, DeltaSnapshot, NetEvents (serialização binária compacta)
│   ├── Superfighters.Net/                # LiteNetLib UDP: HostServer, GameClient, LanDiscovery (Radmin VPN/LAN)
│   ├── Superfighters.Client/             # Executável Raylib-cs (Render matrizes Flash, Áudio, Input, Câmera, UI/Lobby)
│   ├── Superfighters.Server/             # Executável opcional de servidor dedicado headless
│   └── Superfighters.Tools/              # CLI C# para gerar/validar content/base/ a partir de decompiled/
│
└── tests/
    ├── golden/                           # Hitmaps (world/cloud/ladder) e traces do Flash Oracle
    └── Superfighters.Tests/              # xUnit: Paridade Box2D, HitMask, Cinemática, Combate, Net, Mods
```

---

## 4. Regras de Ouro do Port (Anti-Bagunça — Inegociáveis)

1. **Portar ≠ Inventar.** Cada método é lido diretamente de `decompiled/scripts/scripts/Code/` e portado com referência `// AS3: Player.as:4551-4626`. Ramo não portado leva `// TODO(AS3 Arquivo.as:LINHA)` explícito.
2. **Oráculo manda na física e cinemática.** `Superfighters.Tests` compara resultados numéricos contra `tests/golden/` (erro `< 1e-4` px). Se falhar, corrige-se o port — nunca o teste.
3. **Separação estrita Core vs Client.** `Superfighters.Physics`, `Superfighters.Content`, `Superfighters.Core` e `Superfighters.Net` **NUNCA** referenciam `Raylib-cs`.
4. **Tudo data-driven.** Nenhum stat de arma, coordenada de mapa ou tabela de personagem hardcoded em C# — tudo gerado para `content/base/` e lido pelo `ModLoader`.
5. **Progresso verificável.** Cada fase termina com `dotnet build` limpo e `dotnet test` 100% verde.

---

# MARCO v0.1 — VERTICAL SLICE JOGÁVEL & MULTIPLAYER (Storage + Combate Completo + Radmin VPN)

> **Definição de Pronto da v0.1:** Você abre `Superfighters.exe`, escolhe personagem, cria sala (ou joga 2 jogadores no mesmo PC), seus amigos entram automaticamente pela lista LAN/**Radmin VPN** ou por IP direto, e jogam partidas completas de vários rounds no mapa **`Storage`** com física 1:1 do Flash (caixas, barris explosivos, escadas, rampas, plataformas `CLOUD`, portais), combate corpo a corpo + deflexão + todas as 18 armas/powerups, fogo, explosões, destruição de cenário, áudio original dos 74 sons e suporte real a mods em `mods/`.

### Fase 0 — Faxina & Fundação da Solution .NET 8
- [x] **T0.1** Criar branch `feat/csharp-remake`, resgatar `reference/superfighters.swf`, `tests/golden/` (10 arquivos), `sprite_database.json` e núcleo de `tools/`.
- [x] **T0.2** Apagar protótipos antigos (`superfighters-web/`, `archive/`, `docs/`, planos velhos, scripts descartáveis) mantendo `decompiled/` **100% intocado** (5.591 arquivos).
- [ ] **T0.3** Criar `Superfighters.sln` + projetos `Superfighters.Physics`, `Superfighters.Content`, `Superfighters.Core`, `Superfighters.Net`, `Superfighters.Client`, `Superfighters.Server`, `Superfighters.Tools`, `tests/Superfighters.Tests` + `run.ps1` apontando para `%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe`.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* Estrutura da seção 3 → *OUTPUT:* Solution `.NET 8` com NuGets (`Raylib-cs`, `LiteNetLib`, `xunit`) → *VERIFY:* `dotnet build` e `dotnet test` passam com 0 erros.

### Fase 1 — Pipeline de Conteúdo & `ModLoader` (`Superfighters.Content` + `Superfighters.Tools`)
- [ ] **T1.1** Definir schemas JSON limpos em `Superfighters.Content`: `ModManifest`, `MapDef` (caixas, polígonos `IncreaseCorners`, objetos dinâmicos, juntas, portais, spawns), `WeaponDef` (firearms/melee/throwables/powerups + `FireSequence`), `CharacterDef`, `SpriteDatabase`, `MaterialDef`, `SoundTableDef`.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `Weapons.as`, `Maps.as`, `MapPremadeItems.as`, `MaterialsData.as`, `PlayerCharacter.as`, `Sounds.as` → *OUTPUT:* Models + `ModLoader` com suporte a camadas (`content/base/` → `mods/*`) → *VERIFY:* Teste `xUnit` carrega base + mod fictício que altera dano da Pistol e adiciona 1 arma nova.
- [ ] **T1.2** Implementar `Superfighters.Tools` (extrator C# lendo `decompiled/scripts/scripts/Code/`) para gerar `content/base/`: `maps/storage.json`, `weapons/weapons.json` (18 armas/itens exatos), `characters/characters.json` (8 personagens), `materials/materials.json`, `materials/premade_objects.json`, `sounds/sounds.json` (74 sons).
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `decompiled/` → *OUTPUT:* `content/base/` completo e auditável → *VERIFY:* Teste `xUnit` valida contagem exata de caixas, polígonos, objetos, armas, personagens e existência de todos os arquivos de áudio/imagem referenciados em `decompiled/assets/`.

### Fase 2 — Física Box2DFlash 2.0 1:1 & `HitMask2D` (`Superfighters.Physics`)
- [ ] **T2.1** Portar mecanicamente os 74 arquivos de `decompiled/scripts/scripts/Code/Box2D/` (`Common`, `Collision`, `Shapes`, `Dynamics`, `Contacts`, `Joints`, incluindo `b2FilterData.isCloud` e `Step(dt, 20)`) para `Superfighters.Physics`.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `decompiled/scripts/scripts/Code/Box2D/` → *OUTPUT:* `Superfighters.Physics/Box2D/` → *VERIFY:* Testes `xUnit` validam queda livre de caixa, empilhamento, colisão com plataforma `isCloud`, `RevoluteJoint`/`DistanceJoint`/`PrismaticJoint` e determinismo bit-a-bit entre duas instâncias.
- [ ] **T2.2** Implementar `HitMask2D` (`HitTestWorld`, `HitTestCloud`, `HitTestLadder`, suporte a corpos dinâmicos rotacionados do Box2D + `IncreaseCorners`) e validar contra os 3 hitmaps golden.
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* `tests/golden/hitmap_{world,cloud,ladder}.txt` + `content/base/maps/storage.json` → *OUTPUT:* `HitMask2D.cs` → *VERIFY:* Teste `xUnit` valida paridade >99.9% nos 798.000 pontos (world, cloud, ladder) e documenta qualquer diferença residual de rasterização Flash.

### Fase 3 — Loop 24 Hz & Cinemática 1:1 do Jogador (`Superfighters.Core`)
- [ ] **T3.1** Implementar `GameSimulation` (pipeline exato de 14 passos a 24 Hz com `TickRng` determinístico), `MapRuntime` + `MapPremadeItems` (spawn de chão, escadas, rampas, `CLOUD`, caixas, barris, luminárias/juntas do `Storage`).
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `GameMain.as`, `MapPremadeItems.as` → *OUTPUT:* `GameSimulation.cs`, `MapRuntime.cs`, `MapPremadeItems.cs` → *VERIFY:* Teste roda 300 ticks headless no `Storage` sem exceções e com caixas assentadas exatamente sobre o piso.
- [ ] **T3.2** Portar `PlayerState.as` (1.875 linhas), `PlayerAnimation.as` (644 linhas) e toda a cinemática/colisão de `Player.as` (`WalkCollision`, `CollisionSide`, `CollisionFeet*`, `CanLandInMid`, `MovePlayer`, `UpdateSimpleGroundMovement`, `UpdateGroundMovement`, `UpdateAirMovement`, `PlayerLands`, `StairBounce`, `Jump` variável 4 ticks, `Dive`, `Roll`, `Crouch`, `Ladder`, `JumpDownCloud`, `UpdateDynamicMovement` empurrando/subindo caixas).
  - *Agent/Skill:* `game-developer` / `testing-patterns`
  - *INPUT:* `Player.as`, `PlayerState.as`, `PlayerAnimation.as` + `tests/golden/scenario_*.json` → *OUTPUT:* `PlayerState.cs`, `PlayerAnimation.cs`, `Player.Collision.cs`, `Player.Movement.cs` → *VERIFY:* Todos os golden traces (`idle`, `walk_right`, `jump_standing`, `jump_run`, `walk_stair_down`) passam no `xUnit` com erro `< 1e-4` px e flags idênticas.

### Fase 4 — Combate Completo, 18 Armas, Fogo, Explosões e Destruição (`Superfighters.Core`)
- [ ] **T4.1** Portar combate corpo a corpo e dano (`Player.Combat.cs`): combo 1-2-3 de socos/espada/machado/machete, chute aéreo, **deflexão de balas**, agarrar/arremessar, impacto de mergulho (`Dive`) em caixas e inimigos, `Stagger`, `Knockdown`, dano de queda/esmagamento, morte e gibs.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `Player.as` (combate/dano) → *OUTPUT:* `Player.Combat.cs` → *VERIFY:* Testes `xUnit` cobrem combo melee, knockback, deflexão de projétil, dive em caixa e morte.
- [ ] **T4.2** Portar arsenal completo (`Weapons`, `WeaponSpawn`, `Projectiles`, `ProjectilesUpdater`): todas as 8 armas de fogo (sequência de disparo, recuo, dispersão, laser da sniper, penetração por `MaterialData`, foguete da bazuca, chamas do lança-chamas), 4 melee, 2 arremessáveis (Granada com pino/timer 72 ticks + Molotov), 4 powerups (Pills, Medkit, Slowmo 5s/10s), pegar/largar/arremessar arma do chão.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `Weapons.as`, `WeaponSpawn.as`, `Projectiles.as`, `ProjectilesUpdater.as` → *OUTPUT:* `Superfighters.Core/Combat/` → *VERIFY:* Testes `xUnit` disparam e verificam comportamento das 18 armas/itens.
- [ ] **T4.3** Portar `Fires` + `FireNodeData`, `Explosions`, `Deconstructer`, `Portals`, `Slowmo`, `Shake` e regras de round/placar (`PlayersKeeper`, `Scoreboard`).
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* Handlers AS3 correspondentes → *OUTPUT:* Sistemas de caos físico e ciclo de rounds → *VERIFY:* Teste de reação em cadeia (tiro em barril explosivo → explosão radial → propaga fogo em caixas/jogador → rolar apaga fogo → quebra caixas → vitória de round e reset limpo).

### Fase 5 — Cliente Desktop Jogável (`Superfighters.Client` — Raylib-cs)
- [ ] **T5.1** Implementar `FlashSpriteRenderer` lendo `sprite_database.json` + PNGs de `decompiled/assets/` com as matrizes afins exatas do Flash (personagens, armas na mão/chão, caixas/barris, projéteis, fogo, explosões, sangue/madeira/fumaça/estilhaços) + renderização interpolada a 60–144 FPS + overlay de debug (`F1` hitboxes/Box2D).
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `sprite_database.json` + `decompiled/assets/` → *OUTPUT:* `FlashSpriteRenderer.cs`, `ParticleRenderer.cs`, `DebugOverlay.cs` → *VERIFY:* Todos os 8 personagens renderizam alinhados pixel-perfect à hitbox em todas as 55 labels.
- [ ] **T5.2** Portar `Cam.as` (câmera dinâmica multi-jogador com zoom suave + screen shake), `AudioManager` (todos os 74 sons originais + modulação de pitch no Slowmo), `InputManager` (2 jogadores no mesmo teclado + gamepads + rebind salvável) e HUD/Scoreboard de partida (HP, stamina, arma/munição, contagem regressiva, placar de rounds).
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `Cam.as`, `Sounds.as`, `InputKeyboard.as`, `PlayerBars.as`, `Scoreboard.as` → *OUTPUT:* Cliente 100% jogável localmente → *VERIFY:* Partida local 1v1 (2 jogadores no teclado) no mapa `Storage` roda lisa com som, câmera, armas, explosões e múltiplos rounds.

### Fase 6 — Multiplayer Real (Local + Radmin VPN / LAN + IP Direto) — **FECHA v0.1!**
- [ ] **T6.1** Implementar `Superfighters.Core/Snapshots/` (`InputFrame` bitmask, `DeltaSnapshot` binário de jogadores + corpos Box2D ativos + projéteis + fogo + eventos confiáveis de som/partícula/kill/round) + `Superfighters.Net` (`LiteNetLib`: `HostServer`, `GameClient`, interpolação de snapshots no cliente).
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `GameSimulation` → *OUTPUT:* Camada de rede autoritativa a 24 Hz → *VERIFY:* Teste `xUnit` conecta 4 clientes ao `HostServer` com latência simulada (100 ms + 2% perda) sem dessincronizar ou travar.
- [ ] **T6.2** Implementar `LanDiscovery` (broadcast UDP detectando salas automaticamente na rede local e no **Radmin VPN**), UI de Menu Inicial + **Lobby Multiplayer** (Criar Sala, Lista LAN/Radmin, Conectar por IP:Porta, escolha de personagem/time, limite de rounds, pronto/iniciar) + `Superfighters.Server` (servidor dedicado headless).
  - *Agent/Skill:* `game-developer` / `game-development`
  - *INPUT:* `Superfighters.Net` + `Superfighters.Client/UI/` → *OUTPUT:* Fluxo completo Local / Host / Entrar LAN-Radmin / IP Direto → *VERIFY:* 2 instâncias do executável conectadas em localhost/Radmin jogam 3 rounds completos com caixas, fogo, explosões, armas e placar 100% sincronizados.
- [ ] **T6.3** Script de empacotamento portátil (`dotnet publish -r win-x64 --self-contained`) gerando pasta distribuível (`Superfighters.exe` + `content/` + `decompiled/assets/` ou `assets/` + `mods/`) + guia rápido no `README.md` de como jogar no Radmin VPN e como testar um mod simples.
  - *Agent/Skill:* `game-developer` / `clean-code`
  - *INPUT:* `Superfighters.Client` + `Superfighters.Server` → *OUTPUT:* Release portátil `v0.1` pronta pra mandar pros amigos → *VERIFY:* Executável publicado abre e roda fora do repo sem depender do SDK.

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

## Phase X — Checklist Final de Verificação da v0.1

- [ ] `dotnet build -c Release` passa com 0 erros em todos os projetos da `Superfighters.sln`.
- [ ] `dotnet test` passa 100% (HitMask golden, Cinemática golden `< 1e-4` px, Box2DFlash 2.0, Combate/18 armas, Multiplayer simulado e `ModLoader`).
- [ ] Mapa `Storage` validado com todos os 8 personagens, 18 armas/itens, 74 sons, fogo, explosões e destruição de cenário.
- [ ] Multiplayer verificado com 2+ instâncias (Criar Sala → Descoberta LAN/Radmin → Lobby → 3 rounds completos → retorno ao Lobby).
- [ ] Mod de teste em `mods/` (1 arma customizada) carregado sem recompilar C#.
- [ ] `decompiled/` permanece 100% intocado (`git diff decompiled/` vazio, 5.591 arquivos).
- [ ] Build portátil `win-x64 --self-contained` gerada e testada.
