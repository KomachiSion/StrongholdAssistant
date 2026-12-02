const fs = require('node:fs');

module.exports = function selectSeason(activity) {
  const [act, version] = JSON.parse(fs.readFileSync('data/strategies.json', 'utf8')).season.split('/');
  return { act, version, data: activity.activity.AUTOCHESS[act][version] };
};
