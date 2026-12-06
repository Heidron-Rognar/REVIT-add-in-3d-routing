import { type Point } from './routing.ts';

export type RoutingPlane = 'XY' | 'XZ' | 'YZ';
export const PLANES: RoutingPlane[] = ['XY', 'XZ', 'YZ'];
export const planeAxes = (plane: RoutingPlane): [number, number] => plane === 'XY' ? [0, 1] : plane === 'XZ' ? [0, 2] : [1, 2];
export const lockedAxis = (plane: RoutingPlane) => plane === 'XY' ? 2 : plane === 'XZ' ? 1 : 0;
export function cyclePlane(plane: RoutingPlane, reverse = false): RoutingPlane {
  return PLANES[(PLANES.indexOf(plane) + (reverse ? 2 : 1)) % 3];
}
// Snap relative to the last accepted point, never to the world origin. Match C# tie rounding.
export function constrainToPlane(candidate: Point, anchor: Point, plane: RoutingPlane, snap: number, ortho: boolean): Point {
  if (!Number.isFinite(snap) || snap <= 0 || !candidate.every(Number.isFinite) || !anchor.every(Number.isFinite))
    throw new Error('A plane pick needs finite coordinates and a positive snap interval.');
  const [u, v] = planeAxes(plane);
  const round = (n: number) => Math.sign(n) * Math.floor(Math.abs(n) / snap + 0.5) * snap;
  let du = round(candidate[u] - anchor[u]), dv = round(candidate[v] - anchor[v]);
  if (ortho) { if (Math.abs(du) >= Math.abs(dv)) dv = 0; else du = 0; }
  const result: Point = [...anchor]; result[u] += du; result[v] += dv;
  return result;
}
