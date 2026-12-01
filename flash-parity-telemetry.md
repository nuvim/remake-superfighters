# Plano v0.1.5 — Paridade 1:1 com o Flash Original + Gravador de Telemetria ao Vivo

## Overview

Após o teste jogável da **v0.1** (Vertical Slice no mapa `Storage`), identificamos — tanto pelos **2 prints enviados** quanto pela auditoria direta nos scripts AS3 decompilados (`decompiled/scripts/`) e no `swf.xml` — os pontos exatos onde a sensação de jogo, colisão, animações, efeitos e durabilidade de itens ainda divergem do Superfighters original em Flash.

Além da correção guiada pelo código decompilado, este plano inclui a **ferramenta de coleta de telemetria diretamente dentro do SWF original (via Ruffle)** proposta pelo usuário: você joga 1–2 minutos no Flash original com controles normais, o gravador registra posição, velocidade, colisões, mergulho (`Dive`), HP/dano de barris/caixas, tiros, fogo e explosões tick a tick, e um script gera automaticamente **relatórios de divergência (Flash vs C#)** e **testes automáticos de regressão** no projeto.

- **Project Type:** Desktop 2D Action Game — C# (.NET 8) + Raylib-cs + LiteNetLib + Box2DFlash 2.0 (1:1)
- **Branch sugerida:** `feat/v015-flash-parity` (criada a partir de `feat/csharp-remake` `5929b4a`)
- **Regra inegociável:** `decompiled/` (**5.591 arquivos**) e `reference/superfighters.swf` são **somente leitura** (nunca modificados; qualquer SWF instrumentado é gerado em arquivo temporário dentro de `tools/oracle/` e ignorado no Git).

---

## Diagnóstico Técnico (Evidências dos Prints + Código AS3)

| Sintoma Reportado / Print | Causa Raiz Verificada no Código | Fonte AS3 / XML |
|---|---|---|
| **Braço duplo ao mirar (`AIM_PISTOL`)** *(Print 1)* | `tools/extract/build-sprite-db.mjs` salvou apenas 1 `PlaceObject2Tag` por frame, descartando a camada de corpo sem braços (`depth=1`, `characterId=581`). O `FlashSpriteRenderer.cs` desenhou `IDLE` (com braços pendurados!) atrás do `ANIM_WPN` e chutou o pivô `(3, drawH/2)` em vez da origem exata do Flash. | `tools/extract/swf.xml` (`spriteId="649"`, Frame 26/30) |
| **Colchetes `[ ]` permanentes na arma no chão** *(Print 1)* | No Flash, a arma no chão tem sub-clipe `indicator` (`frame 1` = oculto, `frame 2` = `[ ]` branco visível só quando o jogador está no alcance e o slot está ocupado). O extrator exportou o frame com `[ ]` já desenhado e o renderer não separa arma vs indicador. | `Player.as:3481-3545` (`UpdateWeaponGrab`) |
| **Personagem entrando no barril vermelho (`BARREL_EXPLOSIVE`)** *(Print 2)* | Combinação de: (a) offset/centralização do sprite `13×17` vs caixa Box2D `10×14`, (b) `WalkCollision` sondando apenas `dx=1,3` + `UpdateSides` / `CanTakeCover` frente a corpos dinâmicos, e (c) ausência de validação por captura real de coordenadas Flash para contato jogador×objeto dinâmico. | `Player.Collision.cs`, `Player.Movement.cs:777-836`, `MapPremadeItems.as:995-1024, 1706-1740` |
| **Controles não batem com o Flash original** | `InputManager.cs` usou layout customizado (`WASD + Space + F/G/H + E/Q + LeftShift`). No Flash original: **P1 = Setas + N (Melee) + M (Fire/Aim) + `,` (Throw) + `.` (Powerup)** com `UP=Jump`, `DOWN=Kneel/Roll/Dive`, `DOWN+Melee=Trocar Arma`, **auto-pickup em slot vazio**, e **Sprint por duplo toque** (ou tecla dedicada). Além disso, o client 60 FPS não faz *edge-latch* entre ticks de 24 Hz, perdendo toques rápidos. | `Options.as:101-129`, `Player.as:466-475, 7255-7265`, `PlayerState.as:1550-1574` |
| **Mecânica do Mergulho (`Dive`) diferente** | Falta *edge-latch* para duplo-toque de sprint (`_sprintActivationDuration = 3` ticks a 24 Hz) e janela de `Kneel+Dir`, checagem de rotação/âncora do sprite `DIVE` (`characterId=544`, `translateY=-1px`), quebra de vidro/caixa, derrubada de inimigo e transição de aterrissagem `Dive → Roll`. | `Player.as:3260-3298, 7668-7722`, `PlayerState.as:773-792, 1550-1584` |
| **Explosões e efeitos sem sprites originais** | `FlashSpriteRenderer.cs` desenha `DrawCircleV` / `DrawRectangle` procedurais para explosões, fogo, muzzle flash, sangue, cápsulas e rastros de espada — embora **todos os PNGs originais do Flash já estejam extraídos** em `decompiled/assets/sprites/`. | `Effects.as:184-512`, `decompiled/assets/sprites/DefineSprite_998_explosion_circle` (8f), `fire_*`, `muzzle_flash_*`, `blood_*`, `hit_metal_*` |
| **Durabilidade / HP / Resistência dos itens fora do padrão** | `premade_objects.json` e `MapRuntime.cs` não importaram `ResistanceImpact/Fire/Bullet/Explosion`, `Strength`, `FireLifeSpan`, `KickPower`, `KickWeightCalculation`, `CrushDamage`, `PlayerBounce`, `DrawHitBox` real por objeto (ex.: `GASCAN` tem `DrawHitBox=false`) nem o comportamento `BodyDataExplosiveBarrel` (frame 2 de alerta + explosão gerando `BARREL_WRECK` pegando fogo que explode de novo em 3 destroços!). | `MapPremadeItems.as:628-1765`, `BodyDataExplosiveBarrel.as` |
| **Log de sessão do cliente com 0 bytes** | `logs/session_20261201_142939_541.jsonl` ficou vazio porque não havia evento `session_start`, flush periódico nem hook de encerramento (`ProcessExit`), além de o executável portátil gravar em `publish/.../logs/`. | `TelemetryLogger.cs:252-286`, `Program.cs` |

---

## Success Criteria

1. **Gravador de Telemetria no Flash Original funcional com 1 comando:** `.\tools\oracle\record_flash_session.ps1` abre o Flash original jogável no Ruffle, grava todos os ticks/eventos do usuário em `logs/flash_capture_<timestamp>.jsonl` e gera relatório automático `logs/flash_capture_summary.md` + fixtures de teste.
2. **Controles 1:1 com o Flash original + Preset selecionável:** Presets **Clássico Flash** (P1 Setas + `N/M/,/.`, P2 `WASD` + `1/2/3/4`, `UP=Jump`, `DOWN=Kneel/Roll/Dive`, `DOWN+Melee=Swap`, duplo toque = Sprint) e **Moderno WASD** trocáveis no Menu/Opções, com *input edge-latching* 60 FPS → 24 Hz (zero perda de duplo-toque ou pulo rápido).
3. **Mergulho (`Dive`) 1:1 com a gravação do Flash:** Velocidade horizontal/vertical, consumo de energia, janela de Sprint/Dive/Roll, impacto em objetos/inimigos, aterrissagem em rolamento e rotação visual idênticos à captura real do Flash.
4. **Colisão Jogador × Objetos Dinâmicos sem sobreposição:** Johnny nunca atravessa ou entra dentro de `BARREL_EXPLOSIVE`, `BARREL`, `CRATE`, `TABLE`, `CHAIR`, `FILECAB` (validado contra captura do Flash + screenshot automatizado + Watchdog).
5. **Durabilidade & Resistências 100% fiéis ao `MapPremadeItems.as`:** Todos os objetos do mapa `Storage` usam HP, 4 resistências (`Impact/Fire/Bullet/Explosion`), `FireLifeSpan`, `KickPower`, `Strength`, `DrawHitBox` e cadeias de destruição exatas (`BARREL_EXPLOSIVE` → frame 2 → explosão + `BARREL_WRECK` em chamas → 3 destroços; `CRATE` → 3 tábuas; `LAMP_1` → `LAMP_1_B` + vidro + faíscas; `GASCAN` → bola de fogo).
6. **Personagens Multi-Camada (`AIM_*` sem braço duplo) & Armas sem `[ ]` fixo:** Todos os 8 personagens renderizam corpo sem braços + `ANIM_WPN` no pivô exato do Flash; armas no chão exibem `[ ]` **apenas** quando o jogador está no alcance com slot ocupado.
7. **Explosões e Efeitos com Sprites Originais do Flash:** `EXPLOSION_CENTRUM` (1 centro + 6 radiais de `DefineSprite_998_explosion_circle`), `fire_01..03`/`fire_big`/`fire_01_flamethrower`, `muzzle_flash_*`, `blood_1..3`, `hit_metal_*`, `bullet_impact`, `empty_shell_*`, `spark`, `trace_sword/axe/machete_*` e `pickup_sign` todos renderizados com PNGs originais do SWF.
8. **Verificação Completa:** 100% dos testes xUnit passando (42 existentes + novos testes de paridade gerados a partir da captura do Flash), `--smoke-test` com 0 erros/missing sprites, `scripts/verify-v01.ps1` com exit code `0`, e `decompiled/` intacto (5.591 arquivos).

---

## Tech Stack & Infraestrutura (Mantida + Extensões)

- **Runtime do Jogo:** C# / .NET 8, `Raylib-cs` (somente em `Superfighters.Client`), `LiteNetLib` (`Superfighters.Net`), `Box2DFlash 2.0` port 1:1 (`Superfighters.Physics`).
- **Pipeline de Telemetria no Flash Original (já instalado na máquina!):**
  - `tools/ffdec/ffdec-cli.exe` — injeta patches ActionScript em uma **cópia temporária** de `reference/superfighters.swf` → `tools/oracle/telemetry_superfighters.swf`.
  - `C:\Program Files\ruffle\bin\ruffle.exe` — executa o SWF original com janela real, áudio e controles humanos normais, redirecionando todos os `trace("REC|...")` para `logs/flash_capture_*.log`.
  - `Python 3` — `tools/oracle/make_telemetry_swf.py` + `tools/oracle/parse_flash_capture.py` (converte o log cru em JSONL estruturado, resumo em Markdown e fixtures xUnit).
- **Pipeline de Extração de Sprites/Dados:** `tools/extract/build-sprite-db.mjs` + `src/Superfighters.Tools/` → `content/base/` (`sprite_database.json`, `premade_objects.json`, `effects.json`).

---

## File Structure (Arquivos Novos e Alterados)

```text
tools/oracle/
├── make_telemetry_swf.py          # [NOVO] Gera telemetry_superfighters.swf com sitelock bypass + hooks trace("REC|...")
├── record_flash_session.ps1       # [NOVO] 1-click: compila SWF instrumentado, abre Ruffle pro usuário jogar e salva log
├── parse_flash_capture.py         # [NOVO] Converte log do Ruffle em JSONL + diff report + fixtures de teste C#
└── telemetry_superfighters.swf    # [GERADO / GITIGNORED] Nunca sobrescreve reference/superfighters.swf

content/base/
├── characters/sprite_database.json   # [ATUALIZADO] Suporte a layers[] (ex: ANIM depth=1 + ANIM_WPN depth=3 + pivô exato)
├── materials/premade_objects.json    # [ATUALIZADO] HP, 4 resistências, FireLifeSpan, KickPower, Strength, DrawHitBox, Wreck/Debris
└── effects/effects.json              # [NOVO] Mapa 1:1 de Effects.as → sprites/DefineSprite_* (explosões, fogo, muzzle, sangue, etc.)

src/Superfighters.Tools/              # Extratores atualizados para premade_objects.json, sprite_database.json e effects.json
src/Superfighters.Content/Models/     # Novos campos em AnimationLabelDef (Layers), PremadeObjectDef (Resistances), EffectSpriteDef
src/Superfighters.Core/
├── Players/                          # Ajuste 1:1 Dive/Sprint/Controls/Collision/WeaponGrab + eventos de telemetria
├── Simulation/BodyData.cs            # BodyDataExplosiveBarrel (frame 2 alerta + 1-tick detonação) + resistências exatas
├── Stage/MapRuntime.cs               # Spawn fiel ao MapPremadeItems.as + onDestruction (BARREL_WRECK, LAMP_1_B, GASCAN, GLASS)
└── Telemetry/TelemetryLogger.cs      # SessionStart, flush garantido (AutoFlush + ProcessExit), novos eventos de colisão/dive/item

src/Superfighters.Client/
├── Input/InputManager.cs             # Presets Clássico Flash + Moderno WASD + Edge-Latching 60Hz→24Hz
├── Rendering/FlashSpriteRenderer.cs  # Multi-layer characters, pivô exato ANIM_WPN, weapon indicator condicional, sprites reais de explosões/efeitos
└── UI/MenuSystem.cs                  # Seletor de Preset de Controles (Clássico Flash / Moderno WASD) + guia de teclas na tela

tests/Superfighters.Tests/
├── Fixtures/flash_capture_*.json     # [GERADO] Fixtures gravadas da sessão real do usuário no Flash
└── FlashParityCaptureTests.cs        # [NOVO] Replay dos inputs gravados no Flash contra GameSimulation (colisão, dive, durabilidade, explosões)
```

---

## Task Breakdown

### Fase A — Gravador de Telemetria ao Vivo no Flash Original + Correção do Log C# (Prioridade P0)

| ID | Tarefa | Agent / Skills | Dependências | INPUT → OUTPUT → VERIFY |
|---|---|---|---|---|
| **A.1** | Criar `tools/oracle/make_telemetry_swf.py` com hooks `REC\|...` não-invasivos no SWF original | `game-developer` (`@clean-code`, `@python-patterns`) | Nenhuma | **IN:** `reference/superfighters.swf`, `decompiled/scripts/.../{Main,Player,BodyData,Explosions,Fires,Effects,MapPremadeItems}.as` → **OUT:** `tools/oracle/make_telemetry_swf.py` gerando `tools/oracle/telemetry_superfighters.swf` (sitelock bypass + controles humanos 100% normais + `trace("REC\|...")` para teclas, estado/pos/vel/anim/helpRot do jogador, corpos próximos, colisões, dive/roll, dano/destruição de itens, explosões e efeitos) → **VERIFY:** `ffdec-cli` retorna exit 0, SWF abre no Ruffle sem erros e emite linhas `REC\|TICK` no stdout; `git status decompiled/ reference/` limpo. |
| **A.2** | Criar `tools/oracle/record_flash_session.ps1` e `tools/oracle/parse_flash_capture.py` | `game-developer` (`@powershell-windows`, `@python-patterns`) | A.1 | **IN:** Script A.1 + Ruffle local → **OUT:** Launcher 1-click em PowerShell (com roteiro rápido de 60s de ações para o usuário testar: andar/esbarrar no barril, cover, sprint+dive, roll, atirar/explodir barril/caixa/lâmpada, pegar arma) + parser que gera `logs/flash_capture_*.jsonl`, `logs/flash_capture_summary.md` e `tests/Superfighters.Tests/Fixtures/` → **VERIFY:** Teste curto de execução gera JSONL + summary válidos sem erro de parse. |
| **A.3** | Corrigir `TelemetryLogger.cs` e `Program.cs` para nunca gerar log 0 bytes + logar eventos de colisão/dive/item | `game-developer` (`@clean-code`, `@verify-changes`) | Nenhuma | **IN:** `TelemetryLogger.cs`, `Program.cs`, `GameSimulation.cs` → **OUT:** Evento `session_start` imediato, `AutoFlush = true` por linha, hook `AppDomain.CurrentDomain.ProcessExit`, e telemetria de `dive_start/end`, `body_overlap_warning`, `item_damaged/destroyed`, `explosion_triggered` → **VERIFY:** Abrir e fechar o cliente via botão `X` sempre grava `logs/session_*.jsonl` (> 0 bytes) e `logs/latest_summary.md`. |
| **A.4** | **[Marco Interativo com o Usuário]** Sessão de coleta no Flash Original | Usuário + `game-developer` | A.2 | **IN:** Usuário executa `.\tools\oracle\record_flash_session.ps1` e joga ~1–2 min no mapa `Storage` → **OUT:** `logs/flash_capture_*.jsonl` + `logs/flash_capture_summary.md` analisados antes/durante as Fases B–E → **VERIFY:** Captura contém trechos reais de movimento, colisão com barril/caixa, dive, tiros, fogo e explosões. |

---

### Fase B — Controles Originais 1:1 & Mecânica de Mergulho (`Dive` / `Sprint` / `Roll`) (Prioridade P1)

| ID | Tarefa | Agent / Skills | Dependências | INPUT → OUTPUT → VERIFY |
|---|---|---|---|---|
| **B.1** | Implementar Presets de Controle (**Clássico Flash** + **Moderno WASD**) + *Input Edge-Latching* 60Hz→24Hz | `game-developer` (`@game-development`, `@clean-code`) | A.3 | **IN:** `Options.as:101-129`, `InputManager.cs`, `Program.cs`, `MenuSystem.cs` → **OUT:** Preset Clássico Flash (`P1`: Setas + `N/M/,/.`, `UP=Jump`, `DOWN=Kneel/Roll/Dive`, `DOWN+N=Swap`, auto-pickup; `P2`: `WASD` + `1/2/3/4`) e Preset Moderno WASD selecionáveis no menu e persistidos em `keybindings.json`; acumulador de borda (`latchedPressed`/`latchedReleased`) entre frames de render e ticks de 24 Hz → **VERIFY:** Teste unitário confirma que toque de 1 frame a 60 FPS nunca é perdido no passo de 24 Hz; duplo-toque ativa sprint consistentemente. |
| **B.2** | Alinhar `Player.cs` / `Player.Combat.cs` com regras exatas de tecla do Flash (`DOWN+Melee` swap, `UP=Jump`, `Melee` cancela mira, `AutoPickup`) | `game-developer` (`@game-development`, `@clean-code`) | B.1 | **IN:** `Player.as:466-475, 3481-3545, 7239-7285` → **OUT:** `MeleePressed()` checa `CanGrabWeapon && Kneel` → `GrabWeapon()` antes de socar; auto-pickup automático em slot vazio; `Jump` funciona com `UP` sem interferir em mira/escada → **VERIFY:** Testes xUnit cobrindo auto-pickup, swap via `DOWN+Melee`, pulo via `UP` e cancelamento de mira via `Melee`. |
| **B.3** | Polimento 1:1 da mecânica de Mergulho (`Dive` / `ShortDive` / `Roll` / `DiveImpact`) calibrado pela captura do Flash | `game-developer` (`@game-development`, `@systematic-debugging`) | B.2, A.4 *(opcional para calibração fina)* | **IN:** `Player.as:3260-3298, 7668-7730`, `PlayerState.as:1550-1584`, `Player.Movement.cs`, captura Flash → **OUT:** Ajuste exato de `Dive()`, `CanDive()`, `ShortDive`, `HelpRotation` durante voo, colisão/impacto de mergulho com caixas/vidros/inimigos, transição `Dive → Roll` no pouso e âncora visual de `DIVE` (`characterId=544`) → **VERIFY:** Replay da captura do Flash em `FlashParityCaptureTests` bate trajetória `(x, y)` e sequência de estados `RUN → SPRINT → DIVE → ROLL` dentro da tolerância (`≤ 1px`). |

---

### Fase C — Colisão Jogador × Objetos Dinâmicos & Durabilidade/Resistências 1:1 (Prioridade P1)

| ID | Tarefa | Agent / Skills | Dependências | INPUT → OUTPUT → VERIFY |
|---|---|---|---|---|
| **C.1** | Auditar e corrigir colisão Jogador × Corpos Dinâmicos (Bug do Print 2 — Johnny entrando no barril) | `game-developer` (`@systematic-debugging`, `@game-development`) | A.4 *(ou Oracle atual)* | **IN:** `Player.Collision.cs`, `Player.Movement.cs`, `HitMask2D.cs`, `MapRuntime.cs`, `FlashSpriteRenderer.cs`, captura Flash → **OUT:** Correção exata do bloqueio lateral (`WalkCollision` + `CollisionSide` + `UpdateSides` + `CanTakeCover` + verificação de offset visual `DrawDynamicBody` vs `ShapeMC`), garantindo que jogador nunca sobreponha visual ou fisicamente `BARREL_EXPLOSIVE`, `BARREL`, `CRATE`, `TABLE`, `CHAIR` → **VERIFY:** Novo teste xUnit `Player_DoesNotOverlap_ExplosiveBarrel_WhenWalkingOrTakingCover` + screenshot automatizado comprovando separação limpa. |
| **C.2** | Extrair 100% dos atributos de durabilidade/resistência/flags de `MapPremadeItems.as` para `premade_objects.json` | `game-developer` (`@clean-code`) | Nenhuma | **IN:** `MapPremadeItems.as:628-1765`, `src/Superfighters.Tools/`, `PremadeObjectDef.cs` → **OUT:** `premade_objects.json` atualizado com `MaxHp`, `ResistanceImpact`, `ResistanceFire`, `ResistanceBullet`, `ResistanceExplosion`, `Indestructible`, `Strength`, `FireLifeSpan`, `KickPower`, `KickWeightCalculation`, `CrushDamage`, `PlayerFragile`, `PlayerBounce`, `DrawHitBox`, `DrawCloudBox`, `CanBlockExplosions`, `CanBlockFire`, `IsExplosiveBarrel`, `WreckType` → **VERIFY:** `dotnet run --project src/Superfighters.Tools` regenera JSON válido; spot-check automatizado confirma `BARREL_EXPLOSIVE` (`HP=50, Res=(0,0.7,100,100), FireLife=6`), `GASCAN` (`DrawHitBox=false`), `CRATE`, `TABLE`, `CHAIR`, `LAMP_1`, `GLASS`. |
| **C.3** | Portar `BodyDataExplosiveBarrel` + cadeias `onDestruction` 1:1 em `BodyData.cs` e `MapRuntime.cs` | `game-developer` (`@game-development`, `@tdd-workflow`) | C.2 | **IN:** `BodyDataExplosiveBarrel.as`, `MapPremadeItems.as` (`onDestruction` de `BARREL_EXPLOSIVE`, `BARREL_WRECK`, `GASCAN`, `CRATE`, `LAMP_1`, `HANGING_LAMP`, `GLASS`, `TABLE`, `CHAIR`) → **OUT:** Barril explosivo exibe frame 2 (alerta branco/vermelho) por 1 tick antes de detonar, spawna `BARREL_WRECK` em chamas (que pode explodir 2ª vez em 3 `BARREL_DEBRIS_*`) + fogo `BARREL` + explosão; `GASCAN` estoura em fogo `GASCAN`; `LAMP_1` vira `LAMP_1_B` com vidro + faíscas; danos por bala/fogo/impacto/explosão respeitam as 4 resistências exatas → **VERIFY:** Testes xUnit para cada item do mapa `Storage` (quantos tiros/socos/ticks de fogo destroem cada objeto vs Flash). |

---

### Fase D — Sprites Multi-Camada de Personagens (`AIM_*`) & Indicador `[ ]` de Armas (Prioridade P2)

| ID | Tarefa | Agent / Skills | Dependências | INPUT → OUTPUT → VERIFY |
|---|---|---|---|---|
| **D.1** | Atualizar `build-sprite-db.mjs` + `SpriteDatabaseDef` para preservar **todas as camadas** (`layers[]`) por label de animação | `game-developer` (`@clean-code`) | Nenhuma | **IN:** `tools/extract/swf.xml`, `tools/extract/build-sprite-db.mjs`, `SpriteDatabaseDef.cs` → **OUT:** `content/base/characters/sprite_database.json` exportando `layers: [{ depth, name, childId, matrix }]` para todas as 45+ animações dos 8 personagens (preservando `ANIM` sem braços + `ANIM_WPN` em todos os `AIM_*`) → **VERIFY:** Script verifica que todos os 8 personagens têm 2 camadas em `AIM_PISTOL`, `AIM_RIFLE`, `AIM_SHOTGUN`, `AIM_SNIPER`, `AIM_UZI`, `AIM_MAGNUM`, `AIM_BAZOOKA`, `AIM_FLAMETHROWER`, `AIM_GRENADE` e `0` sprites ausentes no `--smoke-test`. |
| **D.2** | Atualizar `FlashSpriteRenderer.DrawPlayer` para desenhar todas as camadas em ordem de `depth` e pivô exato de `ANIM_WPN` | `game-developer` (`@game-development`, `@verify-changes`) | D.1 | **IN:** `FlashSpriteRenderer.cs:283-418`, `sprite_database.json` atualizado → **OUT:** Renderização multi-camada sem fallback para `IDLE`; rotação de `ANIM_WPN` em torno da origem real do Flash (`-minFx, -minFy`) no ombro `(PosX + Facing*mx, PosY + my)` → **VERIFY:** Screenshot automatizado de Johnny mirando pistola/rifle/bazooka/sniper em 0°, +30° e -30° — **zero braço duplo** (correção definitiva do Print 1). |
| **D.3** | Separar sprite da arma no chão do retículo `[ ]` (mostrar `[ ]` apenas quando no alcance de troca) | `game-developer` (`@game-development`) | B.2 | **IN:** `decompiled/assets/sprites/DefineSprite_*_wpn_*`, `swf.xml` (clipe `indicator`), `Player.cs` (`IndicationWeaponBodyId`), `WorldSnapshot.cs`, `FlashSpriteRenderer.cs` → **OUT:** Armas no chão renderizadas limpas (sem `[ ]`); quando o jogador está no raio de pickup com slot ocupado, o `[ ]` branco original do Flash aparece ao redor apenas daquela arma → **VERIFY:** Screenshot automatizado confirma arma distante sem `[ ]` e arma próxima (com slot ocupado) com `[ ]`. |

---

### Fase E — Explosões & Efeitos com Sprites Originais do Flash (`Effects.as`) (Prioridade P2)

| ID | Tarefa | Agent / Skills | Dependências | INPUT → OUTPUT → VERIFY |
|---|---|---|---|---|
| **E.1** | Criar `content/base/effects/effects.json` mapeando 1:1 os efeitos de `Effects.as` para os PNGs em `decompiled/assets/sprites/` | `game-developer` (`@clean-code`) | Nenhuma | **IN:** `Effects.as:184-512`, `decompiled/assets/sprites/` → **OUT:** `content/base/effects/effects.json` + loader em `Superfighters.Content` catalogando `explosion_circle` (8f), `fire_circle` (6f), `fire_big` (5f), `fire_01..03` (10f), `fire_01_flamethrower` (7f), `muzzle_flash_pistol/rifle/shotgun/sniper/bazooka`, `smoke_weapon_muzzle`, `blood_1..3`, `blood_particle_big/small`, `gib_effect` (3f), `bullet_impact` (3f), `hit_metal_1_1..3_1`, `electric_1..3`, `hit_paper`, `spark`, `empty_shell_small/shotgun/big`, `trace_sword/axe/machete_01..03`, `trace_bazooka_rocket`, `pickup_sign` (15f) → **VERIFY:** `--smoke-test` pré-carrega e valida **100% dos sprites de efeito** com 0 erros. |
| **E.2** | Substituir desenhos procedurais em `FlashSpriteRenderer.cs` + `RenderWorldState.cs` pelos sprites animados originais do Flash | `game-developer` (`@game-development`, `@verify-changes`) | E.1 | **IN:** `Effects.as:257-290` (`EXPLOSION_CENTRUM` = 1 centro + 6 radiais a cada 60°, raio 12..19px), `FlashSpriteRenderer.cs:186-226, 420-462`, `RenderWorldState.cs` → **OUT:** Explosões com nuvem multi-sprite animada `explosion_circle`, fogo real animado (`fire_01..03` / `fire_big` / `fire_01_flamethrower`), muzzle flashes orientados pelo ângulo da arma, sangue/estilhaços/faíscas/rastros de espada/cápsulas físicas e ícone flutuante `pickup_sign` ao pegar arma → **VERIFY:** Captura de screenshot durante explosão de barril + tiro + golpe de espada comprova sprites pixel-art originais do Flash em ação (sem círculos vetoriais genéricos). |

---

### Phase X — Verificação Final & Regressão Contra Captura do Flash

- [x] **X.1 — Paridade contra Gravação Real do Usuário no Flash (`FlashParityCaptureTests.cs`):** Fixture dourada compacta (`tests/Superfighters.Tests/Fixtures/flash_capture_golden.json`, extraída de `logs/flash_capture_20261201_155432.jsonl`) + 9 novos testes em `FlashParityCaptureTests.cs` validando `InputEdgeLatch` 60Hz→24Hz + duplo-toque Sprint, controles Clássico Flash (`AutoPickup` + `DOWN+Melee` swap + `Melee` aborta mira), trajetória/rotação `-12.81° (+1.5°/tick)` e pouso em `ROLL` do `DIVE`, resistências/durabilidade de `BARREL_EXPLOSIVE`/`BARREL`/`CRATE`/`GASCAN`/`LAMP_1`/`HANGING_LAMP`, reação em 2 estágios `BARREL_EXPLOSIVE → BARREL_WRECK → BARREL_DEBRIS_01..03`, `GASCAN` só fogo sem onda de choque, separação física Jogador × Barril, `sprite_database.json` multi-camada dos 8 lutadores e presença em disco de 100% dos sprites em `content/base/effects/effects.json`.
- [x] **X.2 — Suíte Completa xUnit (Release):** `dotnet test Superfighters.sln -c Release` — **52/52 testes passando** (43 existentes + 9 novos de paridade Flash), 0 avisos, 0 erros.
- [x] **X.3 — Smoke Test & Auditoria Visual:** `Superfighters.Client --smoke-test` validou **2.882 sprites pré-carregados (0 faltando)**, **71 sons (0 faltando)**, **0 erros de Watchdog**, e `--visual-audit` gerou e auditou visualmente os 4 prints em `logs/audit_v015_*.png` (`AIM_PISTOL` sem braço duplo + rifle limpo sem `[ ]` e rifle próximo com `[ ]`, `COVER`/`KNEEL` sem invasão do barril, `DIVE` via `HELPMC` inclinado `-9.81°`, e `EXPLOSION_CENTRUM` com sprites originais `DefineSprite_998_explosion_circle`).
- [x] **X.4 — Verificação Integrada & Build Portátil:** `scripts/verify-v01.ps1 -Version v0.1.5` (exit code 0), pacote portátil `publish/Superfighters-v0.1.5-win-x64/` validado rodando `--smoke-test` a partir de `$env:TEMP`, `decompiled/` intacto (**5.591 arquivos**, `git diff decompiled/` vazio) e `reference/superfighters.swf` intocado.
- [x] **X.5 — Checagem de Arquitetura:** **0 referências** a `Raylib-cs` fora de `Superfighters.Client` (`Physics`, `Content`, `Core`, `Net`, `Server` 100% headless).

## ✅ PHASE X COMPLETE — v0.1.5 1:1 Flash Parity Verified & Packaged
