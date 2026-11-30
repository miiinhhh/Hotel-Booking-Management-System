import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import ts from 'typescript';

const source = await readFile(new URL('../src/services/roomSelection.ts', import.meta.url), 'utf8');
const { outputText } = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2020 } });
const { resolveRoomSelection } = await import(`data:text/javascript;base64,${Buffer.from(outputText).toString('base64')}`);

// Khách chọn HẠNG phòng; thẻ chỉ mang một phòng xếp tạm (id) cùng roomTypeId.
// resolveRoomSelection nhận DANH SÁCH availability mới nhất và tự chọn đủ số phòng trống cùng hạng.
const card = { id: '11', roomTypeId: 5, hotelId: 1, name: 'Old name', requestedGuests: 1,
  packages: [{ id: 'base', pricePerNight: 100 }], allInclusiveDetail: { pricePerNight: 100 } };
const room = (roomId, extra = {}) =>
  ({ roomId, hotelId: 1, areaId: 1, roomTypeId: 5, roomTypeName: 'Executive', roomNumber: String(200 + roomId), floor: 2, capacity: 3, price: 275, ...extra });

test('changed dates use the latest rate, capacity and type name without mutating the old card', () => {
  const result = resolveRoomSelection(card, [room(11)], 1, '2026-11-20', '2026-11-22', 3);
  assert.equal(result.totalPrice, 550);
  assert.equal(result.room.checkIn, '2026-11-20');
  assert.equal(result.room.checkOut, '2026-11-22');
  assert.equal(result.room.name, 'Executive');
  assert.equal(result.room.requestedGuests, 3);
  assert.deepEqual(result.room.roomIds, [11]);
  assert.equal(result.room.packages[0].pricePerNight, 275);
  assert.equal(result.room.allInclusiveDetail.pricePerNight, 275);
  assert.equal(card.packages[0].pricePerNight, 100);
  assert.equal(card.name, 'Old name');
});

test('when the pre-assigned room is taken, another free room of the same type is used', () => {
  const result = resolveRoomSelection(card, [room(12, { price: 300 })], 1, '2026-11-20', '2026-11-21', 2);
  assert.equal(result.room.roomId, 12);
  assert.equal(result.room.id, '12');
  assert.equal(result.totalPrice, 300);
});

test('ignores rooms of other hotels and other room types', () => {
  const latest = [room(30, { hotelId: 2, price: 10 }), room(31, { roomTypeId: 9, roomTypeName: 'Suite', price: 20 }), room(32, { price: 400 })];
  const result = resolveRoomSelection(card, latest, 1, '2026-11-20', '2026-11-21', 2);
  assert.deepEqual(result.room.roomIds, [32]);
  assert.equal(result.totalPrice, 400);
});

test('several rooms: pre-assigned room first, then cheapest; price and capacity are summed', () => {
  const latest = [room(13, { price: 250 }), room(11, { price: 300 }), room(12, { price: 200 })];
  const result = resolveRoomSelection({ ...card, quantity: 2 }, latest, 1, '2026-11-20', '2026-11-22', 6);
  assert.deepEqual(result.room.roomIds, [11, 12]);
  assert.equal(result.room.quantity, 2);
  assert.equal(result.room.name, '2 × Executive');
  assert.equal(result.totalPrice, (300 + 200) * 2);
  // 2 phòng × 3 khách = 6: thêm 1 khách là quá sức chứa.
  assert.throws(() => resolveRoomSelection({ ...card, quantity: 2 }, latest, 1, '2026-11-20', '2026-11-22', 7), /chưa đủ cho 7 khách/);
});

test('not enough free rooms of the type cannot reach checkout', () => {
  assert.throws(() => resolveRoomSelection({ ...card, quantity: 3 }, [room(11), room(12)], 1, '2026-11-20', '2026-11-22', 2), /chỉ còn 2 phòng trống/);
  assert.throws(() => resolveRoomSelection(card, [], 1, '2026-11-20', '2026-11-22', 2), /chỉ còn 0 phòng trống/);
  assert.throws(() => resolveRoomSelection(card, [room(11, { hotelId: 2 })], 1, '2026-11-20', '2026-11-22', 2), /chỉ còn 0 phòng trống/);
});

test('reduced capacity, invalid guest count and invalid dates cannot reach checkout', () => {
  assert.throws(() => resolveRoomSelection(card, [room(11, { capacity: 1 })], 1, '2026-11-20', '2026-11-22', 2), /Sức chứa/);
  for (const guests of [0, 1.5])
    assert.throws(() => resolveRoomSelection(card, [room(11)], 1, '2026-11-20', '2026-11-22', guests), /Sức chứa/);
  for (const [start, end] of [['bad', 'date'], ['2026-11-20', '2026-11-20'], ['2026-11-22', '2026-11-20'], ['2026-11-20', '2027-11-20']])
    assert.throws(() => resolveRoomSelection(card, [room(11)], 1, start, end, 2), /1 đến 90 đêm/);
});
