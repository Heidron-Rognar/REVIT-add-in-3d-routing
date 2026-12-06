// Millimetres, Revit-style internal XYZ axes (Z up). Simulation only: no fitting solver.
export type Point = [number, number, number];
export type End = 'A' | 'B';
export interface Pipe {
  id: string;
  name: string;
  points: [Point, Point];
  diameter: number;
  system: string;
  type: string;
  level: string;
  connected: End[];
  generated?: boolean;
}
export interface Route {
  id: string;
  sourceKey: string;
  points: Point[];
  diameter: number;
  system: string;
  type: string;
  level: string;
  startFitting: 'Union' | 'Elbow';
}
export const SAMPLE_PIPES: Pipe[] = [
  { id: 'P-001', name: 'Chilled water supply', points: [[-4000, 0, 1800], [0, 0, 1800]], diameter: 100, system: 'CHWS · Hydronic supply', type: 'Steel · Standard', level: 'Level 01', connected: ['A'] },
  { id: 'P-002', name: 'Chilled water return', points: [[-4000, 4000, 2400], [1000, 4000, 2400]], diameter: 150, system: 'CHWR · Hydronic return', type: 'Steel · Standard', level: 'Level 01', connected: [] },
];
export const DEFAULT_OFFSETS = '0, 0, 0\n3000, 0, 0\n3000, 2500, 0\n3000, 2500, 1500';
export const MAX_POINTS = 200;
export const add = (a: Point, b: Point): Point => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
export const subtract = (a: Point, b: Point): Point => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
export const length = (p: Point) => Math.hypot(...p);
export const distance = (a: Point, b: Point) => length(subtract(a, b));
const unit = (p: Point): Point => {
  const n = length(p);
  if (!Number.isFinite(n) || n <= 1e-12) throw new Error('Connection directions must be finite and non-zero.');
  return p.map(v => v / n) as Point;
};
const dot = (a: Point, b: Point) => a.reduce((sum, v, i) => sum + v * b[i], 0);
export const keyFor = (id: string, end: End) => `${id}:${end}`;
export const anchorFor = (pipe: Pipe, end: End) => pipe.points[end === 'A' ? 0 : 1];
export const outwardFor = (pipe: Pipe, end: End) => unit(subtract(pipe.points[end === 'A' ? 0 : 1], pipe.points[end === 'A' ? 1 : 0]));
export const isOccupied = (pipe: Pipe, end: End, routes: Route[]) => pipe.connected.includes(end) || routes.some(r => r.sourceKey === keyFor(pipe.id, end));
export function allPipes(routes: Route[]): Pipe[] {
  return [...SAMPLE_PIPES, ...routes.map(route => ({
    id: route.id, name: 'Simulated extension', points: route.points.slice(-2) as [Point, Point],
    diameter: route.diameter, system: route.system, type: route.type, level: route.level,
    connected: ['A'] as End[], generated: true,
  }))];
}
export function parseOffsets(text: string): Point[] {
  const rows = text.split(/\r?\n/).map(row => row.trim()).filter(Boolean);
  if (rows.length < 2 || rows.length > MAX_POINTS) throw new Error(`Enter between 2 and ${MAX_POINTS} XYZ rows.`);
  const points = rows.map((row, index) => {
    const values = row.split(',').map(v => v.trim());
    if (values.length !== 3 || values.some(v => !/^[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?$/.test(v) || !Number.isFinite(Number(v))))
      throw new Error(`Row ${index + 1}: enter X, Y, Z using finite numbers and decimal points.`);
    const result = values.map(Number) as Point;
    if (result.some(v => Math.abs(v) > 100000)) throw new Error(`Row ${index + 1}: keep demo offsets within ±100,000 mm.`);
    return result;
  });
  if (points[0].some(v => v !== 0)) throw new Error('The first row must be 0, 0, 0: the selected pipe endpoint.');
  return points;
}
export function normalize(points: Point[]): Point[] {
  if (points.length < 2 || points.length > MAX_POINTS) throw new Error(`A route needs 2 to ${MAX_POINTS} points.`);
  const result: Point[] = [];
  for (const point of points) {
    if (!point.every(Number.isFinite)) throw new Error('Coordinates must be finite.');
    if (result.length && distance(result[result.length - 1], point) < 3) throw new Error('Segments must be at least 3 mm. Remove duplicate or nearby points.');
    while (result.length >= 2) {
      const a = result[result.length - 2], b = result[result.length - 1];
      const cosine = dot(unit(subtract(b, a)), unit(subtract(point, b)));
      if (cosine < -1 + 1e-10) throw new Error('The route doubles back on itself. Remove the reversing point.');
      if (cosine < 1 - 1e-10) break;
      result.pop();
    }
    result.push([...point]);
  }
  return result;
}
export function classifyStart(outward: Point, direction: Point): 'Union' | 'Elbow' {
  const cosine = dot(unit(outward), unit(direction));
  if (cosine < -1 + 1e-8) throw new Error('The first segment doubles back into the source pipe. Route outward or turn away.');
  return cosine > 1 - 1e-8 ? 'Union' : 'Elbow';
}
export function previewRoute(pipe: Pipe, end: End, text: string, routes: Route[]) {
  if (isOccupied(pipe, end, routes)) throw new Error('This endpoint is already connected. Select an open endpoint.');
  const offsets = normalize(parseOffsets(text));
  const startFitting = classifyStart(outwardFor(pipe, end), subtract(offsets[1], offsets[0]));
  const points = offsets.map(point => add(anchorFor(pipe, end), point));
  if (points.some(p => p.some(v => Math.abs(v) > 150000))) throw new Error('The route is outside the demo scene limits.');
  const totalLength = points.slice(1).reduce((sum, point, i) => sum + distance(points[i], point), 0);
  return { points, startFitting, totalLength, segments: points.length - 1, elbows: points.length - 2 };
}
export const formatOffsets = (points: Point[]) => points.map(p => p.map(v => Number(v.toFixed(3))).join(', ')).join('\n');
export function straightOffsets(pipe: Pipe, end: End) {
  return formatOffsets([[0, 0, 0], outwardFor(pipe, end).map(v => v * 3000) as Point]);
}
