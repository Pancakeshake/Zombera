/* sim-interior-furniture.js - Recognizable multi-part 3D furniture for all 20+ real
   Zombera Shared Building Library room types (Bedroom, Kitchen, Dining, LivingRoom,
   Studio Living/Kitchen, Bathroom, Utility/Pantry, Office, Briefing, Reception, StaffRoom,
   SalesFloor, Warehouse/Storage, JailCell, Classroom, ExamRoom, VehicleBay/Workshop,
   LiftShaft, Entry/Hallway). Emits into a batched geometry adder for ultra-low draw calls. */

function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }

function addBedroom(put, x, y, z, rw, rd, m) {
  const bw = clamp(rw * 0.44, 0.95, 1.55), bd = clamp(rd * 0.46, 1.35, 1.95);
  const bx = x + (rw > 3.0 ? rw * 0.06 : 0), bz = z - rd * 0.05;
  put(bw, 0.22, bd, bx, y + 0.11, bz, m.darkWood);
  put(bw + 0.08, 0.78, 0.1, bx, y + 0.39, bz - bd * 0.48, m.darkWood);
  put(bw * 0.94, 0.24, bd * 0.74, bx, y + 0.34, bz + bd * 0.11, m.fabricBed);
  put(bw * 0.94, 0.22, bd * 0.24, bx, y + 0.33, bz - bd * 0.33, m.pillowWhite);
  for (const s of [-0.22, 0.22]) put(bw * 0.34, 0.12, 0.28, bx + bw * s, y + 0.48, bz - bd * 0.32, m.pillowWhite);
  if (rw > bw + 1.0) {
    const nx = bx + bw * 0.5 + 0.28;
    put(0.42, 0.48, 0.4, nx, y + 0.24, bz - bd * 0.32, m.darkWood);
    put(0.16, 0.2, 0.16, nx, y + 0.58, bz - bd * 0.32, m.pillowWhite);
  }
  if (rw > 2.5 && rd > 2.2) put(0.5, 1.62, clamp(rd * 0.34, 0.85, 1.45), x - rw * 0.36, y + 0.81, z + rd * 0.1, m.applianceDark);
}

function addKitchen(put, x, y, z, rw, rd, m) {
  const cw = clamp(rw * 0.54, 1.05, 2.5), cx = x - 0.26, kz = z - rd * 0.3;
  put(cw, 0.84, 0.58, cx, y + 0.42, kz, m.applianceWhite);
  put(cw + 0.04, 0.06, 0.62, cx, y + 0.87, kz, m.applianceDark);
  put(cw * 0.58, 0.5, 0.32, cx - 0.08, y + 1.48, kz - 0.12, m.applianceWhite);
  put(0.62, 1.68, 0.62, cx + cw * 0.5 + 0.34, y + 0.84, kz, m.applianceDark);
  put(0.54, 0.06, 0.5, cx - cw * 0.24, y + 0.92, kz, m.applianceDark);
  if (rd > 2.35) {
    const iw = clamp(rw * 0.4, 0.95, 1.45), iz = z + rd * 0.16;
    put(iw, 0.8, 0.6, x, y + 0.4, iz, m.applianceWhite);
    put(iw + 0.06, 0.06, 0.66, x, y + 0.83, iz, m.applianceDark);
    for (const ox of (iw > 1.15 ? [-0.34, 0.34] : [0])) put(0.28, 0.52, 0.28, x + ox, y + 0.26, iz + 0.46, m.darkWood);
  }
}

function addLivingKitchen(put, x, y, z, rw, rd, m) {
  const cw = clamp(rw * 0.48, 1.1, 2.1), kz = z - rd * 0.32;
  put(cw, 0.84, 0.54, x - 0.2, y + 0.42, kz, m.applianceWhite);
  put(cw + 0.04, 0.06, 0.58, x - 0.2, y + 0.87, kz, m.applianceDark);
  put(0.56, 1.62, 0.56, x - 0.2 + cw * 0.5 + 0.3, y + 0.81, kz, m.applianceDark);
  if (rd > 2.3) {
    const sw = clamp(rw * 0.48, 1.2, 2.0), sz = z + rd * 0.16;
    put(Math.min(2.2, rw * 0.56), 0.024, Math.min(1.5, rd * 0.38), x, y + 0.012, sz, m.rugWarm);
    put(sw, 0.36, 0.76, x, y + 0.18, sz + 0.18, m.fabricSofa);
    put(sw, 0.44, 0.18, x, y + 0.5, sz + 0.48, m.fabricSofa);
    put(sw * 0.54, 0.34, 0.42, x, y + 0.17, sz - 0.52, m.darkWood);
  }
}

function addDining(put, x, y, z, rw, rd, m) {
  const tw = clamp(rw * 0.46, 1.15, 2.1), td = clamp(rd * 0.34, 0.82, 1.15);
  put(Math.min(rw * 0.72, tw + 0.9), 0.02, Math.min(rd * 0.68, td + 0.9), x, y + 0.01, z, m.rugWarm);
  put(tw, 0.07, td, x, y + 0.74, z, m.darkWood);
  for (const sx of [-0.42, 0.42]) for (const sz of [-0.4, 0.4]) put(0.08, 0.72, 0.08, x + sx * tw, y + 0.36, z + sz * td, m.darkWood);
  const cols = tw > 1.55 ? [-0.28, 0.28] : [0];
  for (const cx of cols) {
    for (const side of [-1, 1]) {
      const cz = z + side * (td * 0.5 + 0.3);
      put(0.42, 0.06, 0.42, x + cx * tw, y + 0.44, cz, m.doorWood);
      put(0.42, 0.46, 0.07, x + cx * tw, y + 0.68, cz + side * 0.18, m.doorWood);
      put(0.34, 0.42, 0.34, x + cx * tw, y + 0.21, cz, m.darkWood);
    }
  }
  put(0.26, 0.08, 0.26, x, y + 0.81, z, m.cushionRed);
}

function addLounge(put, x, y, z, rw, rd, m) {
  const sw = clamp(rw * 0.5, 1.3, 2.2), sd = 0.8, sz = z - rd * 0.14;
  put(Math.min(2.6, rw * 0.64), 0.024, Math.min(2.1, rd * 0.56), x, y + 0.012, z + 0.08, m.rugWarm);
  put(sw, 0.36, sd, x, y + 0.18, sz, m.fabricSofa);
  put(sw, 0.46, 0.2, x, y + 0.52, sz - sd * 0.38, m.fabricSofa);
  for (const s of [-1, 1]) {
    put(0.18, 0.26, sd, x + s * sw * 0.46, y + 0.46, sz, m.fabricSofa);
    put(0.24, 0.22, 0.14, x + s * sw * 0.24, y + 0.48, sz - sd * 0.19, m.cushionRed);
  }
  if (rd > 2.25) {
    const cz = sz + sd * 0.5 + 0.5;
    put(sw * 0.6, 0.07, 0.54, x, y + 0.38, cz, m.darkWood);
    put(sw * 0.46, 0.34, 0.4, x, y + 0.17, cz, m.darkWood);
  }
  if (rd > 3.1) {
    const tz = z + rd * 0.34;
    put(Math.min(1.4, rw * 0.4), 0.42, 0.38, x, y + 0.21, tz, m.darkWood);
    put(Math.min(1.05, rw * 0.32), 0.54, 0.06, x, y + 0.72, tz, m.applianceDark);
  }
}

function addBathroom(put, x, y, z, rw, rd, m) {
  const tw = clamp(rw * 0.54, 0.95, 1.55), td = clamp(rd * 0.3, 0.56, 0.74), tz = z - rd * 0.28;
  put(tw, 0.5, td, x, y + 0.25, tz, m.applianceWhite);
  put(tw - 0.18, 0.04, td - 0.18, x, y + 0.51, tz, m.extWall);
  if (rd > 1.65) {
    const vz = z + rd * 0.22, vw = clamp(rw * 0.36, 0.6, 0.98);
    put(vw, 0.74, 0.46, x - rw * 0.2, y + 0.37, vz, m.darkWood);
    put(vw + 0.04, 0.08, 0.5, x - rw * 0.2, y + 0.78, vz, m.applianceWhite);
    put(0.36, 0.38, 0.48, x + rw * 0.24, y + 0.19, vz, m.applianceWhite);
    put(0.38, 0.42, 0.18, x + rw * 0.24, y + 0.56, vz + 0.17, m.applianceWhite);
  }
}

function addOffice(put, x, y, z, rw, rd, m) {
  const dw = clamp(rw * 0.48, 1.0, 1.65), dd = 0.68, dz = z - rd * 0.12, cz = dz + dd * 0.5 + 0.4;
  put(dw, 0.07, dd, x, y + 0.72, dz, m.darkWood);
  for (const s of [-0.38, 0.38]) put(0.3, 0.69, dd - 0.06, x + dw * s, y + 0.345, dz, m.darkWood);
  put(0.54, 0.34, 0.05, x, y + 0.96, dz - 0.14, m.applianceDark);
  put(0.44, 0.09, 0.44, x, y + 0.44, cz, m.applianceDark);
  put(0.42, 0.42, 0.08, x, y + 0.68, cz + 0.19, m.applianceDark);
}

function addUtilityOrPantry(put, x, y, z, rw, rd, m) {
  const uz = z - rd * 0.26, w = clamp(rw * 0.56, 0.85, 1.6);
  put(w, 1.56, 0.42, x, y + 0.78, uz, m.darkWood);
  for (const sy of [0.42, 0.92, 1.38]) put(w - 0.08, 0.22, 0.32, x, y + sy, uz + 0.04, m.applianceWhite);
  if (rd > 1.9) put(0.62, 0.84, 0.62, x + rw * 0.2, y + 0.42, z + rd * 0.2, m.applianceWhite);
}

function addBriefingOrStaff(put, x, y, z, rw, rd, m) {
  const tw = clamp(rw * 0.56, 1.4, 3.2), td = clamp(rd * 0.36, 0.9, 1.4);
  put(tw, 0.08, td, x, y + 0.74, z, m.darkWood);
  put(tw * 0.6, 0.7, td * 0.45, x, y + 0.35, z, m.applianceDark);
  const n = clamp(Math.floor(tw / 0.8), 2, 4);
  for (let i = 0; i < n; i++) {
    const ox = -tw * 0.36 + (n > 1 ? (i / (n - 1)) * tw * 0.72 : 0);
    for (const s of [-1, 1]) put(0.38, 0.46, 0.38, x + ox, y + 0.23, z + s * (td * 0.5 + 0.32), m.fabricSofa);
  }
}

function addReception(put, x, y, z, rw, rd, m) {
  const cw = clamp(rw * 0.58, 1.4, 2.8);
  put(cw, 1.05, 0.65, x, y + 0.525, z - rd * 0.14, m.darkWood);
  put(cw + 0.06, 0.07, 0.72, x, y + 1.08, z - rd * 0.14, m.applianceWhite);
  put(0.48, 0.32, 0.06, x, y + 1.28, z - rd * 0.14, m.applianceDark);
}

function addSalesFloor(put, x, y, z, rw, rd, m) {
  const rows = clamp(Math.floor(rd / 2.4), 1, 3);
  const sw = clamp(rw * 0.54, 1.3, 3.4);
  for (let i = 0; i < rows; i++) {
    const rz = z + (rows === 1 ? 0 : (-0.26 + (i / (rows - 1)) * 0.52) * rd);
    put(sw, 1.42, 0.08, x, y + 0.71, rz, m.applianceDark);
    for (const sx of [-0.46, 0, 0.46]) put(0.06, 1.44, 0.54, x + sx * sw, y + 0.72, rz, m.applianceDark);
    for (const sy of [0.36, 0.82, 1.28]) put(sw, 0.05, 0.52, x, y + sy, rz, m.doorWood);
    put(sw * 0.36, 0.22, 0.38, x - sw * 0.22, y + 0.96, rz, m.applianceWhite);
    put(sw * 0.32, 0.24, 0.36, x + sw * 0.24, y + 0.5, rz, m.cushionRed);
  }
}

function addWarehouseOrStorage(put, x, y, z, rw, rd, m) {
  const sw = clamp(rw * 0.56, 1.1, 3.4);
  put(sw, 1.85, 0.68, x, y + 0.925, z - rd * 0.22, m.applianceDark);
  put(sw * 0.82, 0.46, 0.54, x - sw * 0.06, y + 0.45, z - rd * 0.22, m.doorWood);
  put(sw * 0.7, 0.46, 0.54, x + sw * 0.06, y + 1.22, z - rd * 0.22, m.doorWood);
  if (rd > 2.2) put(0.75, 0.68, 0.75, x + rw * 0.18, y + 0.34, z + rd * 0.18, m.doorWood);
}

function addJailCell(put, x, y, z, rw, rd, m) {
  const bw = clamp(rw * 0.44, 0.8, 1.1), bd = clamp(rd * 0.55, 1.4, 1.9);
  put(bw, 0.42, bd, x - rw * 0.22, y + 0.21, z, m.applianceDark);
  put(bw * 0.9, 0.12, bd * 0.92, x - rw * 0.22, y + 0.48, z, m.fabricBed);
  put(0.42, 0.44, 0.42, x + rw * 0.24, y + 0.22, z - rd * 0.24, m.applianceWhite);
}

function addClassroom(put, x, y, z, rw, rd, m) {
  put(clamp(rw * 0.34, 1.1, 1.6), 0.74, 0.64, x, y + 0.37, z - rd * 0.3, m.darkWood);
  const cols = clamp(Math.floor(rw / 1.5), 2, 3);
  for (let c = 0; c < cols; c++) {
    const ox = -rw * 0.26 + (c / Math.max(1, cols - 1)) * rw * 0.52;
    put(0.78, 0.68, 0.52, x + ox, y + 0.34, z + rd * 0.12, m.doorWood);
  }
}

function addExamOrWard(put, x, y, z, rw, rd, m) {
  put(0.88, 0.64, clamp(rd * 0.48, 1.4, 1.95), x - rw * 0.1, y + 0.32, z, m.applianceWhite);
  put(0.82, 0.12, 1.35, x - rw * 0.1, y + 0.68, z, m.fabricBed);
  put(0.48, 0.86, 0.42, x + rw * 0.26, y + 0.43, z - rd * 0.18, m.applianceDark);
}

function addVehicleBayOrWorkshop(put, x, y, z, rw, rd, m) {
  const bw = clamp(rw * 0.52, 1.4, 2.8);
  put(bw, 0.88, 0.66, x, y + 0.44, z - rd * 0.32, m.darkWood);
  put(0.68, 0.96, 0.52, x + bw * 0.5 + 0.42, y + 0.48, z - rd * 0.32, m.cushionRed);
}

function addLiftShaft(put, x, y, z, rw, rd, m) {
  put(Math.max(0.6, rw - 0.24), 0.08, Math.max(0.6, rd - 0.24), x, y + 0.04, z, m.applianceDark);
}

function addEntryOrHall(put, x, y, z, rw, rd, m) {
  if (rw > 1.8 && rd > 1.8) put(Math.min(1.2, rw * 0.45), 0.02, Math.min(0.85, rd * 0.35), x, y + 0.01, z, m.rugWarm);
}

const MATCHERS = [
  [/living\s*\/\s*kitchen|kitchen\s*\/\s*living/, addLivingKitchen],
  [/kitchen/, addKitchen],
  [/dining/, addDining],
  [/bed|master|dorm/, addBedroom],
  [/bath|wc|toilet|restroom/, addBathroom],
  [/lounge|living|family/, addLounge],
  [/utility|pantry|laundry|mudroom|boiler/, addUtilityOrPantry],
  [/briefing|conference|meeting|staff|break/, addBriefingOrStaff],
  [/reception|lobby|counter|checkout/, addReception],
  [/sales|shop|retail|store|market|showroom|cafe|bar|pub|restaurant/, addSalesFloor],
  [/warehouse|storage|stock|archive|vault|closet/, addWarehouseOrStorage],
  [/jail|cell|holding/, addJailCell],
  [/class|lecture|library/, addClassroom],
  [/exam|ward|clinic|medical|surgery|dental|vet/, addExamOrWard],
  [/vehicle|bay|garage|workshop|mechanic/, addVehicleBayOrWorkshop],
  [/lift|elev/, addLiftShaft],
  [/office|study|admin|desk/, addOffice],
  [/entry|hall|foyer|concourse|corridor/, addEntryOrHall]
];

export function populateRoomFurniture(putBox, rm, bx, floorY, bz, rw, rd, mats) {
  if (rw < 1.1 || rd < 1.1) return;
  const low = (String(rm.type || '') + ' ' + String(rm.label || '') + ' ' + String(rm.id || '')).toLowerCase();
  if (/stair/.test(low)) return;
  const usableW = Math.max(0.8, rw - 0.42);
  const usableD = Math.max(0.8, rd - 0.42);
  for (const [rx, fn] of MATCHERS) {
    if (rx.test(low)) { fn(putBox, bx, floorY + 0.12, bz, usableW, usableD, mats); return; }
  }
  if (usableW > 1.8 && usableD > 1.8) addOffice(putBox, bx, floorY + 0.12, bz, usableW, usableD, mats);
}
