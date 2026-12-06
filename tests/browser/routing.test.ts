import { test } from 'node:test';
import assert from 'node:assert/strict';
import { SAMPLE_PIPES, DEFAULT_OFFSETS, allPipes, anchorFor, classifyStart, formatOffsets, isOccupied, normalize, outwardFor, parseOffsets, previewRoute, straightOffsets, type Route } from '../../src/routing.ts';

test('the default 3D route has the expected metrics and union', () => {
  const result = previewRoute(SAMPLE_PIPES[0], 'B', DEFAULT_OFFSETS, []);
  assert.equal(result.segments, 3);
  assert.equal(result.elbows, 2);
  assert.equal(result.totalLength, 7000);
  assert.equal(result.startFitting, 'Union');
  assert.deepEqual(result.points[0], [0, 0, 1800]);
  assert.deepEqual(result.points[3], [3000, 2500, 3300]);
});
test('malformed, non-finite, empty, out-of-scene and non-zero-anchor inputs are rejected', () => {
  for (const text of ['', '0,0,0', '1,0,0\n3000,0,0', '0,0,0\nNaN,0,0', '0,0,0\nInfinity,0,0', '0,0,0\n,0,0', '0,0,0\n0xFF,0,0', '0,0,0\n1,2', '0,0,0\n1,2,3,4', '0,0,0\n100001,0,0'])
    assert.throws(() => parseOffsets(text), Error, text);
});
test('decimal, exponent, whitespace and Windows newlines parse', () => {
  assert.deepEqual(parseOffsets(' 0, 0, 0\r\n\r\n1.5e3, -0.25, +.5 '), [[0, 0, 0], [1500, -0.25, 0.5]]);
});
test('point count is bounded', () => {
  assert.throws(() => parseOffsets(Array(201).fill('0,0,0').join('\n')), /between 2 and 200/);
});
test('collinear points merge, bends and vertical rises remain', () => {
  assert.deepEqual(normalize([[0, 0, 0], [1000, 0, 0], [2000, 0, 0]]), [[0, 0, 0], [2000, 0, 0]]);
  assert.equal(normalize(parseOffsets(DEFAULT_OFFSETS)).length, 4);
});
test('zero length, short segments and exact reversals are rejected', () => {
  assert.throws(() => normalize([[0, 0, 0], [0, 0, 0]]), /3 mm/);
  assert.throws(() => normalize([[0, 0, 0], [2, 0, 0]]), /3 mm/);
  assert.throws(() => normalize([[0, 0, 0], [3000, 0, 0], [1500, 0, 0]]), /doubles back/);
});
test('start fitting classification handles both ends, bends, risers and reversals', () => {
  assert.equal(classifyStart([1, 0, 0], [3000, 0, 0]), 'Union');
  assert.equal(classifyStart([-1, 0, 0], [-3000, 0, 0]), 'Union');
  assert.equal(classifyStart([1, 0, 0], [0, 3000, 0]), 'Elbow');
  assert.equal(classifyStart([1, 0, 0], [0, 0, 3000]), 'Elbow');
  assert.throws(() => classifyStart([1, 0, 0], [-3000, 0, 0]), /doubles back/);
  assert.throws(() => classifyStart([0, 0, 0], [3000, 0, 0]), /non-zero/);
});
test('occupied source is rejected instead of selecting the other end', () => {
  assert.equal(isOccupied(SAMPLE_PIPES[0], 'A', []), true);
  assert.throws(() => previewRoute(SAMPLE_PIPES[0], 'A', DEFAULT_OFFSETS, []), /already connected/);
  assert.equal(isOccupied(SAMPLE_PIPES[0], 'B', []), false);
});
test('negative-end preset points outward and retains its own anchor', () => {
  const result = previewRoute(SAMPLE_PIPES[1], 'A', straightOffsets(SAMPLE_PIPES[1], 'A'), []);
  assert.equal(result.startFitting, 'Union');
  assert.deepEqual(result.points, [[-4000, 4000, 2400], [-7000, 4000, 2400]]);
});
test('committed source occupancy, generated free end, inheritance and undo behavior', () => {
  const source = SAMPLE_PIPES[0];
  const preview = previewRoute(source, 'B', DEFAULT_OFFSETS, []);
  const route: Route = { id: 'R-001', sourceKey: 'P-001:B', points: preview.points, diameter: source.diameter, system: source.system, type: source.type, level: source.level, startFitting: preview.startFitting };
  const routes = [route];
  assert.equal(isOccupied(source, 'B', routes), true);
  assert.throws(() => previewRoute(source, 'B', DEFAULT_OFFSETS, routes), /already connected/);
  const generated = allPipes(routes).at(-1)!;
  assert.equal(generated.diameter, source.diameter);
  assert.equal(generated.system, source.system);
  assert.equal(isOccupied(generated, 'A', routes), true);
  assert.equal(isOccupied(generated, 'B', routes), false);
  assert.deepEqual(anchorFor(generated, 'B'), [3000, 2500, 3300]);
  assert.deepEqual(outwardFor(generated, 'B'), [0, 0, 1]);
  const extension = previewRoute(generated, 'B', straightOffsets(generated, 'B'), routes);
  assert.equal(extension.startFitting, 'Union');
  assert.equal(extension.points[1][2], 6300);
  assert.equal(isOccupied(source, 'B', routes.slice(0, -1)), false);
  assert.equal(allPipes([]).length, 2);
});
test('coordinate formatting round-trips to millimetre precision', () => {
  const points = parseOffsets('0,0,0\n1234.125, -12.5, 3000');
  assert.deepEqual(parseOffsets(formatOffsets(points)), points);
});

test('Tab plane cycling wraps forward and backward', async () => {
  const { cyclePlane } = await import('../../src/planes.ts');
  assert.equal(cyclePlane('XY'), 'XZ');
  assert.equal(cyclePlane('XZ'), 'YZ');
  assert.equal(cyclePlane('YZ'), 'XY');
  assert.equal(cyclePlane('XY', true), 'YZ');
});
test('plane picking preserves the locked coordinate and snaps from the latest point', async () => {
  const { constrainToPlane } = await import('../../src/planes.ts');
  const anchor: [number, number, number] = [125, 325, 1800];
  assert.deepEqual(constrainToPlane([1000, 500, 9000], anchor, 'XY', 250, false), [1125, 575, 1800]);
  assert.deepEqual(constrainToPlane([1000, 9999, 3800], anchor, 'XZ', 250, true), [125, 325, 3800]);
  assert.deepEqual(constrainToPlane([9999, 2325, 3800], anchor, 'YZ', 250, false), [125, 2325, 3800]);
  assert.deepEqual(constrainToPlane([-125, -125, 0], [0, 0, 0], 'XY', 250, false), [-250, -250, 0]);
  assert.throws(() => constrainToPlane([0, 0, 0], anchor, 'XY', 0, true), /positive/);
});
