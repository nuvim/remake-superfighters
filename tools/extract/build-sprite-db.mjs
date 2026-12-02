import fs from 'node:fs';
import path from 'node:path';

const XML_PATH = path.resolve('tools/extract/swf.xml');
const SPRITES_DIR = path.resolve('decompiled/assets/sprites');
const OUTPUT_DIR = path.resolve('content/base/characters');
const OUTPUT_FILE = path.join(OUTPUT_DIR, 'sprite_database.json');

// Known fighters + hitarea + burnt/blood overlays mapped by SWF DefineSpriteTag spriteId
const CHARACTER_SPRITES = {
  1372: 'player_billy',
  799: 'player_boris',
  649: 'player_johnny',
  1513: 'player_scott',
  1686: 'player_funnyman',
  1827: 'player_mac',
  1968: 'player_jeff',
  1162: 'player_agent',
  409: 'player_hitarea',
  1209: 'player_burnt',
  958: 'player_blood'
};

function getAttr(attrStr, name) {
  const m = attrStr.match(new RegExp(`\\b${name}="([^"]*)"`));
  return m ? m[1] : null;
}

function parseMatrix(innerXml) {
  const m = innerXml.match(/<matrix([^>]*)\/>/);
  if (!m) return { sx: 1, r0: 0, r1: 0, sy: 1, x: 0, y: 0, rotation: 0 };
  const a = m[1];
  const hasScale = getAttr(a, 'hasScale') === 'true';
  const hasRotate = getAttr(a, 'hasRotate') === 'true';
  const sx = hasScale ? parseFloat(getAttr(a, 'scaleX') ?? '1') : 1;
  const sy = hasScale ? parseFloat(getAttr(a, 'scaleY') ?? '1') : 1;
  const r0 = hasRotate ? parseFloat(getAttr(a, 'rotateSkew0') ?? '0') : 0;
  const r1 = hasRotate ? parseFloat(getAttr(a, 'rotateSkew1') ?? '0') : 0;
  const x = parseFloat(getAttr(a, 'translateX') ?? '0') / 20.0;
  const y = parseFloat(getAttr(a, 'translateY') ?? '0') / 20.0;
  const rotation = hasRotate ? (Math.atan2(r0, sx) * 180) / Math.PI : 0;
  return { sx, r0, r1, sy, x, y, rotation };
}

function round3(v) {
  return Math.round(v * 1000) / 1000;
}

function main() {
  console.log(`[build-sprite-db] Reading XML from ${XML_PATH}...`);
  if (!fs.existsSync(XML_PATH)) {
    console.error(`Error: XML file not found at ${XML_PATH}`);
    process.exit(1);
  }

  const xml = fs.readFileSync(XML_PATH, 'utf-8');

  // 1. Parse all DefineShape* shapeBounds (twips -> pixels)
  const shapeBounds = new Map();
  const shapeRegex = /<item\s+type="DefineShape[^"]*"([^>]*)>[\s\S]*?<shapeBounds([^>]*)\/>/g;
  let sm;
  while ((sm = shapeRegex.exec(xml)) !== null) {
    const idStr = getAttr(sm[1], 'shapeId');
    if (!idStr) continue;
    const id = parseInt(idStr, 10);
    const attrs = sm[2];
    const xmin = parseInt(getAttr(attrs, 'Xmin') ?? '0', 10) / 20.0;
    const xmax = parseInt(getAttr(attrs, 'Xmax') ?? '0', 10) / 20.0;
    const ymin = parseInt(getAttr(attrs, 'Ymin') ?? '0', 10) / 20.0;
    const ymax = parseInt(getAttr(attrs, 'Ymax') ?? '0', 10) / 20.0;
    shapeBounds.set(id, { minX: xmin, minY: ymin, maxX: xmax, maxY: ymax });
  }

  // 2. Parse all DefineSpriteTags with full persistent display list across frames
  const sprites = new Map();
  const spriteRegex = /<item\s+type="DefineSpriteTag"([^>]*)>([\s\S]*?)<\/subTags>\s*<\/item>/g;
  const tagRegex = /<item\s+type="(FrameLabelTag|PlaceObject2Tag|PlaceObject3Tag|RemoveObject2Tag|ShowFrameTag)"([^>/]*)(?:\/>|>([\s\S]*?)<\/item>)/g;

  let spm;
  while ((spm = spriteRegex.exec(xml)) !== null) {
    const spAttrs = spm[1];
    const sidStr = getAttr(spAttrs, 'spriteId');
    const fcStr = getAttr(spAttrs, 'frameCount');
    if (!sidStr || !fcStr) continue;
    const spriteId = parseInt(sidStr, 10);
    const frameCount = parseInt(fcStr, 10);
    const body = spm[2];

    const frames = [];
    const labels = {};
    const displayList = new Map();
    let frameIndex = 1;
    let currentLabel = null;

    tagRegex.lastIndex = 0;
    let tm;
    while ((tm = tagRegex.exec(body)) !== null) {
      const tagType = tm[1];
      const attrs = tm[2] || '';
      const inner = tm[3] || '';

      if (tagType === 'FrameLabelTag') {
        const nm = getAttr(attrs, 'name');
        if (nm) currentLabel = nm.toUpperCase();
      } else if (tagType === 'PlaceObject2Tag' || tagType === 'PlaceObject3Tag') {
        const depthStr = getAttr(attrs, 'depth');
        if (!depthStr) continue;
        const depth = parseInt(depthStr, 10);
        const move = getAttr(attrs, 'placeFlagMove') === 'true';
        const hasChar = getAttr(attrs, 'placeFlagHasCharacter') === 'true';
        const hasMat = getAttr(attrs, 'placeFlagHasMatrix') === 'true';
        const hasClip = getAttr(attrs, 'placeFlagHasClipDepth') === 'true';
        const prev = displayList.get(depth);

        const charIdStr = getAttr(attrs, 'characterId');
        const characterId = hasChar && charIdStr ? parseInt(charIdStr, 10) : (prev ? prev.characterId : null);
        const name = getAttr(attrs, 'name') || (move && prev ? prev.name : null);
        const matrix = hasMat ? parseMatrix(inner) : (move && prev ? { ...prev.matrix } : { sx: 1, r0: 0, r1: 0, sy: 1, x: 0, y: 0, rotation: 0 });
        const clipDepth = hasClip ? parseInt(getAttr(attrs, 'clipDepth') ?? '0', 10) : (move && prev ? prev.clipDepth : 0);

        if (characterId !== null) {
          displayList.set(depth, { depth, characterId, name, matrix, clipDepth });
        }
      } else if (tagType === 'RemoveObject2Tag') {
        const depthStr = getAttr(attrs, 'depth');
        if (depthStr) displayList.delete(parseInt(depthStr, 10));
      } else if (tagType === 'ShowFrameTag') {
        const layers = Array.from(displayList.values())
          .sort((a, b) => a.depth - b.depth)
          .map(l => ({ ...l, matrix: { ...l.matrix } }));

        frames.push({ frameNumber: frameIndex, label: currentLabel, layers });

        if (currentLabel) {
          const visibleLayers = layers.filter(l => l.clipDepth === 0);
          const last = visibleLayers[visibleLayers.length - 1] || null;
          labels[currentLabel] = {
            frameNumber: frameIndex,
            childId: last ? last.characterId : null,
            childName: last ? last.name : null,
            matrix: last
              ? {
                  x: round3(last.matrix.x),
                  y: round3(last.matrix.y),
                  scaleX: round3(last.matrix.sx),
                  scaleY: round3(last.matrix.sy),
                  rotation: round3(last.matrix.rotation)
                }
              : null,
            layers: visibleLayers.map(l => ({
              depth: l.depth,
              childId: l.characterId,
              childName: l.name,
              matrix: {
                x: round3(l.matrix.x),
                y: round3(l.matrix.y),
                scaleX: round3(l.matrix.sx),
                scaleY: round3(l.matrix.sy),
                rotation: round3(l.matrix.rotation)
              }
            }))
          };
        }

        frameIndex++;
        currentLabel = null;
      }
    }

    sprites.set(spriteId, { spriteId, frameCount, frames, labels });
  }

  console.log(`[build-sprite-db] Parsed ${shapeBounds.size} shapes and ${sprites.size} sprites.`);

  // 3. Recursive exact SWF axis-aligned bounding box calculator (matches FFDec PNG canvas origin)
  const boundsCache = new Map();
  function getSpriteBounds(cid, visiting = new Set()) {
    if (boundsCache.has(cid)) return boundsCache.get(cid);
    if (visiting.has(cid)) return null;
    if (shapeBounds.has(cid)) {
      const b = shapeBounds.get(cid);
      boundsCache.set(cid, b);
      return b;
    }
    const sp = sprites.get(cid);
    if (!sp) return null;

    visiting.add(cid);
    let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
    let found = false;

    for (const fr of sp.frames) {
      for (const lay of fr.layers) {
        if (lay.clipDepth > 0) continue;
        const cb = getSpriteBounds(lay.characterId, visiting);
        if (!cb) continue;
        const { sx, r0, r1, sy, x: tx, y: ty } = lay.matrix;
        const corners = [
          [cb.minX, cb.minY],
          [cb.maxX, cb.minY],
          [cb.minX, cb.maxY],
          [cb.maxX, cb.maxY]
        ];
        for (const [cx, cy] of corners) {
          const wx = sx * cx + r1 * cy + tx;
          const wy = r0 * cx + sy * cy + ty;
          if (wx < minX) minX = wx;
          if (wx > maxX) maxX = wx;
          if (wy < minY) minY = wy;
          if (wy > maxY) maxY = wy;
          found = true;
        }
      }
    }
    visiting.delete(cid);

    const res = found ? { minX, minY, maxX, maxY } : null;
    boundsCache.set(cid, res);
    return res;
  }

  // 4. Scan exported PNG directories on disk
  const spriteFrameCounts = {};
  for (const dirName of fs.readdirSync(SPRITES_DIR)) {
    const match = dirName.match(/^DefineSprite_(\d+)/);
    if (match) {
      const id = parseInt(match[1], 10);
      const fullPath = path.join(SPRITES_DIR, dirName);
      if (fs.statSync(fullPath).isDirectory()) {
        const files = fs.readdirSync(fullPath).filter(f => f.endsWith('.png'));
        spriteFrameCounts[id] = {
          dirName,
          frameCount: files.length
        };
      }
    }
  }

  // 5. Build output database with multi-layer labels, exact bounds, and HELPMC inner sprite links
  const database = {
    generatedAt: new Date().toISOString(),
    characters: {},
    subSprites: {}
  };

  function registerSubSprite(childId) {
    if (!childId || database.subSprites[childId] || !spriteFrameCounts[childId]) return;
    const subSpriteObj = sprites.get(childId);
    const bounds = getSpriteBounds(childId);
    const offX = bounds ? round3(bounds.minX) : 0;
    const offY = bounds ? round3(bounds.minY) : 0;
    const bw = bounds ? round3(bounds.maxX - bounds.minX) : 0;
    const bh = bounds ? round3(bounds.maxY - bounds.minY) : 0;

    // Detect inner HELPMC sprite (used by DIVE, FALL_F, FALL_B, ROCKET_RIDE for unrotated runtime HelpRotation)
    // and inner DOLL sprite (used by GRABBED for victim GrabRotation = -diver.HelpRotation)
    // plus named weapon sockets (FIRE_CENTER, LAZER_CENTER, AIM_POSITION, MUZZLE_CENTER, SHELL_CENTER) on ANIM_WPN.
    let helpMcChildId = null;
    let helpMcX = 0;
    let helpMcY = 0;
    let dollChildId = null;
    let dollX = 0;
    let dollY = 0;
    let sockets = null;
    if (subSpriteObj && subSpriteObj.frames.length > 0) {
      const f0Layers = subSpriteObj.frames[0].layers;
      const helpLayer = f0Layers.find(
        l => l.name && l.name.toUpperCase() === 'HELPMC' && spriteFrameCounts[l.characterId]
      );
      if (helpLayer) {
        helpMcChildId = helpLayer.characterId;
        helpMcX = round3(helpLayer.matrix.x);
        helpMcY = round3(helpLayer.matrix.y);
      }

      const dollLayer = f0Layers.find(
        l => l.name && l.name.toUpperCase() === 'DOLL' && spriteFrameCounts[l.characterId]
      );
      if (dollLayer) {
        dollChildId = dollLayer.characterId;
        dollX = round3(dollLayer.matrix.x);
        dollY = round3(dollLayer.matrix.y);
      }

      const sockMap = {
        FIRE_CENTER: 'fireCenter',
        LAZER_CENTER: 'lazerCenter',
        AIM_POSITION: 'aimPosition',
        MUZZLE_CENTER: 'muzzleCenter',
        SHELL_CENTER: 'shellCenter'
      };
      for (const l of f0Layers) {
        if (!l.name) continue;
        const key = sockMap[l.name.toUpperCase()];
        if (key) {
          if (!sockets) sockets = {};
          sockets[key] = { x: round3(l.matrix.x), y: round3(l.matrix.y) };
        }
      }
    }

    const frameCount = spriteFrameCounts[childId].frameCount;
    const frames = [];
    for (let i = 0; i < frameCount; i++) {
      frames.push({ x: offX, y: offY });
    }

    const entry = {
      spriteId: childId,
      dirName: spriteFrameCounts[childId].dirName,
      frameCount,
      basePath: `/assets/sprites/${spriteFrameCounts[childId].dirName}/`,
      offsetX: offX,
      offsetY: offY,
      boundsWidth: bw,
      boundsHeight: bh,
      helpMcChildId,
      helpMcX,
      helpMcY,
      dollChildId,
      dollX,
      dollY,
      frames
    };
    if (sockets) entry.sockets = sockets;
    database.subSprites[childId] = entry;

    if (helpMcChildId) {
      registerSubSprite(helpMcChildId);
    }
    if (dollChildId) {
      registerSubSprite(dollChildId);
    }
  }

  for (const [idStr, charName] of Object.entries(CHARACTER_SPRITES)) {
    const id = parseInt(idStr, 10);
    const sprite = sprites.get(id);
    if (!sprite) continue;

    database.characters[charName] = {
      spriteId: id,
      frameCount: sprite.frameCount,
      labels: sprite.labels
    };

    for (const info of Object.values(sprite.labels)) {
      if (info.childId) registerSubSprite(info.childId);
      for (const layer of info.layers || []) {
        registerSubSprite(layer.childId);
      }
    }
  }

  if (!fs.existsSync(OUTPUT_DIR)) {
    fs.mkdirSync(OUTPUT_DIR, { recursive: true });
  }

  fs.writeFileSync(OUTPUT_FILE, JSON.stringify(database, null, 2), 'utf-8');
  console.log(`[build-sprite-db] Saved ${OUTPUT_FILE}`);
  const johnny = database.characters['player_johnny'];
  console.log(
    `[build-sprite-db] Johnny labels: ${Object.keys(johnny?.labels || {}).length}, subSprites: ${Object.keys(database.subSprites).length}`
  );
  console.log(
    `[build-sprite-db] Johnny COVER offset:`,
    database.subSprites[johnny?.labels?.COVER?.childId]?.offsetX,
    database.subSprites[johnny?.labels?.COVER?.childId]?.offsetY
  );
  console.log(
    `[build-sprite-db] Johnny AIM_PISTOL layers:`,
    JSON.stringify(johnny?.labels?.AIM_PISTOL?.layers)
  );
  console.log(
    `[build-sprite-db] Johnny DIVE helpMc:`,
    database.subSprites[johnny?.labels?.DIVE?.childId]?.helpMcChildId
  );
}

main();
