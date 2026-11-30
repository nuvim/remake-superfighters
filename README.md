# Superfighters Remake (C# / .NET 8)

> Remake autêntico 1:1 do clássico **Superfighters (2011)** em **C# (.NET 8) + Raylib-cs + LiteNetLib + Box2DFlash 2.0**, com **multiplayer nativo (Local, Radmin VPN/LAN e Online)** e **arquitetura orientada a mods**.

---

## Plano Mestre Ativo

- **[superfighters-csharp-remake.md](./superfighters-csharp-remake.md)** — Único plano ativo, contendo o diagnóstico, stack aprovada, escopo do **Vertical Slice v0.1** (Storage + Combate Completo + Multiplayer LAN/Radmin VPN) e roteiro até a v0.3.

---

## Estrutura do Repositório

```text
remake-superfighters/
├── superfighters-csharp-remake.md   # Plano mestre ativo
├── decompiled/                      # [INTOCÁVEL] 442 classes AS3 + 5.149 assets do Flash
├── reference/                       # superfighters.swf original (usado pelo Oráculo)
├── content/base/                    # Dados oficiais gerados do Flash (JSON)
├── mods/                            # Mods do usuário (novas armas, mapas, personagens, sons)
├── src/                             # Solution .NET 8 (criada na Fase 0)
├── tests/golden/                    # Hitmaps e traces golden extraídos do SWF real
└── tools/                           # FFDec, extratores e Oráculo Flash
```

---

## Créditos
Superfighters é uma criação original da **MythoLogic Interactive** (Johan Hjärpe & Alexander Lemetti). Projeto sem fins lucrativos para preservação técnica, multiplayer entre amigos e modding.
