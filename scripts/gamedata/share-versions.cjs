// 按产品目录里的名字比较实际效果，避免把上游棋子重新编号记为玩法变化。
const fs = require('node:fs');
const path = require('node:path');
const { isDeepStrictEqual } = require('node:util');

function readData(dir, file) {
  return JSON.parse(fs.readFileSync(path.join(dir, file), 'utf8'));
}

function traits(state) {
  return state.traits.map(t => t.traitDescription.replace(
    /[(（]已[^()（）]*\{showtag_value_\d+\}[^()（）]*[)）]/gu, ''
  )).join('；');
}

function versionChanges(oldDir, newDir) {
  const old = readData(oldDir, 'operators.json').operators;
  const current = readData(newDir, 'operators.json').operators;
  const pool = ops => new Set(ops.filter(o => o.inShopPool !== false && !o.diy).map(o => o.name));
  const oldPool = pool(old), newPool = pool(current);
  const added = [...newPool].filter(name => !oldPool.has(name));
  const removed = [...oldPool].filter(name => !newPool.has(name));
  const oldOperators = new Map(old.map(o => [o.name, o]));
  const effect = [], covenant = [];
  for (const op of current) {
    const prev = oldOperators.get(op.name);
    if (!prev) continue;
    const from = traits(prev.normal), to = traits(op.normal);
    if (from !== to || traits(prev.elite) !== traits(op.elite))
      effect.push({ name: op.name, from, to });
    const before = [...prev.coreCovenants, ...prev.additionalCovenants];
    const after = [...op.coreCovenants, ...op.additionalCovenants];
    if (!isDeepStrictEqual(before, after)) covenant.push({ name: op.name, from: before, to: after });
  }
  const oldEffects = readData(oldDir, 'covenant_effects.json').covenants;
  const newEffects = readData(newDir, 'covenant_effects.json').covenants;
  const ids = readData(newDir, 'covenant_ids.json');
  const covenants = Object.entries(newEffects)
    .filter(([name, value]) => Object.hasOwn(oldEffects, name) && !isDeepStrictEqual(oldEffects[name], value))
    .map(([name]) => ({ id: ids[name], name }));
  return { added, removed, effect, covenant, covenants };
}

function updateVersions(file, fingerprint, client, season, oldDir, newDir) {
  const log = JSON.parse(fs.readFileSync(file, 'utf8'));
  const last = log.versions.at(-1);
  if (last.fingerprints.at(-1) === fingerprint) {
    if (client && client !== last.client)
      console.log(`客户端从 ${last.client} 变为 ${client}，指纹仍为 ${fingerprint}，阵容码无法区分版本，本次未追加记录。`);
    return;
  }
  // 没有 client.txt 的临时表按当前客户端演练，输出只写入演练目录。
  if (!client || client === last.client) {
    last.fingerprints.push(fingerprint);
  } else {
    const changes = versionChanges(oldDir, newDir);
    log.versions.push({ client, season, fingerprints: [fingerprint], changes });
  }
  fs.writeFileSync(file, JSON.stringify(log, null, 2) + '\n');
}

module.exports = { updateVersions };
