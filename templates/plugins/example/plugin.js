// @ts-check
/// <reference path="../marshal.d.ts" />

/**
 * Every tool of plugin.yaml is an exported function with the same name.
 * @param {{}} args the arguments of the call, as declared in `parameters`
 * @param {Marshal} marshal
 */
export function current(args, marshal) {
  const { latitude, longitude } = marshal.settings;
  const response = marshal.http.get('weather', 'forecast', {
    query: { latitude, longitude, current: 'temperature_2m,wind_speed_10m' },
  });
  if (!response.ok) {
    marshal.fail('unavailable', `The weather service answered ${response.status}.`);
  }

  // Return only what helps the model: a few named values instead of the whole response.
  const { temperature_2m, wind_speed_10m } = response.json().current;
  return { temperature: temperature_2m, windSpeed: wind_speed_10m };
}
