(() => {
  'use strict';

  const radians = Math.PI / 180;
  const clamp = (x, low, high) => Math.min(high, Math.max(low, x));

  function ambientLight(p, n) {
    // ASSUMPTION: inward facing surfaces see less of the studio. Estimate the loss from the
    // normals of each CAD face, so a bore stays dark even where its far wall is off screen.
    let x = 0, y = 0, z = 0;
    for (let i = 0; i < p.length; i += 3) {
      x += p[i];
      y += p[i+1];
      z += p[i+2];
    }
    let inward = 0;
    for (let i = 0; i < p.length; i += 3) {
      const u = x*3/p.length-p[i], v = y*3/p.length-p[i+1], w = z*3/p.length-p[i+2];
      inward += (u*n[i]+v*n[i+1]+w*n[i+2])/(Math.sqrt(u*u+v*v+w*w) || 1);
    }
    return 1-clamp(3*inward/p.length-.18, 0, .48);
  }

  function readMesh(buffer) {
    // LIMIT: the site writer emits untransformed CAD faces with packed positions, normals and indices.
    // A different layout must keep its poster instead of silently showing a distorted part.
    const header = new DataView(buffer);
    if (header.getUint32(0, true) !== 0x46546c67 || header.getUint32(4, true) !== 2) throw Error();
    const size = header.getUint32(12, true);
    const file = JSON.parse(new TextDecoder().decode(new Uint8Array(buffer, 20, size)));
    if (file.nodes.some(n => n.matrix || n.translation || n.rotation || n.scale)) throw Error();
    function values(index, dimension) {
      const a = file.accessors[index];
      const view = file.bufferViews[a.bufferView];
      const Type = {5121: Uint8Array, 5123: Uint16Array, 5125: Uint32Array, 5126: Float32Array}[a.componentType];
      if (view.byteStride && view.byteStride !== Type.BYTES_PER_ELEMENT * dimension) throw Error();
      const offset = 28 + size + (view.byteOffset || 0) + (a.byteOffset || 0);
      return new Type(buffer, offset, a.count * dimension);
    }

    const positions = [], normals = [], indices = [], ambient = [];
    for (const mesh of file.meshes) {
      for (const face of mesh.primitives) {
        if (face.mode !== undefined && face.mode !== 4) continue;
        const base = positions.length / 3;
        const p = values(face.attributes.POSITION, 3), n = values(face.attributes.NORMAL, 3);
        const ids = values(face.indices, 1), light = ambientLight(p, n);
        for (let i = 0; i < ids.length; i += 3) ambient.push(light);
        for (const i of ids) indices.push(base + i);
        for (const v of p) positions.push(v);
        for (const v of n) normals.push(v);
      }
    }
    if (!indices.length || positions.length !== normals.length) throw Error();
    return {ambient, points: new Float32Array(positions), normals: new Float32Array(normals),
            indices: new Uint32Array(indices)};
  }

  function project(mesh, view, width, height) {
    const {points, normals} = mesh;
    const {theta, phi, target, distance, zoom} = view;
    const ct = Math.cos(theta), st = Math.sin(theta), cp = Math.cos(phi), sp = Math.sin(phi);
    const vertices = new Float32Array(points.length * 2);
    let left = Infinity, bottom = Infinity, top = -Infinity, right = -Infinity;
    for (let i = 0, j = 0; i < points.length; i += 3, j += 6) {
      const x = points[i] - target[0], y = points[i+1] - target[1], z = points[i+2] - target[2];
      const along = st*x + ct*z;
      const k = distance / (distance - sp*along - cp*y);
      const u = (ct*x - st*z)*k, v = (sp*y - cp*along)*k;
      left = Math.min(left, u);
      right = Math.max(right, u);
      bottom = Math.min(bottom, v);
      top = Math.max(top, v);
      vertices[j] = u;
      vertices[j+1] = v;
      vertices[j+2] = k;
      const a = normals[i], b = normals[i+1], c = normals[i+2];
      vertices[j+3] = k*(ct*a - st*c);
      vertices[j+4] = k*(sp*b - cp*(st*a + ct*c));
      vertices[j+5] = k*(cp*b + sp*(st*a + ct*c));
    }
    const scale = zoom * Math.min(.9*width/(right-left), .88*height/(top-bottom));
    const cx = width*.5 - scale*(right+left)*.5;
    const cy = height*.48 + scale*(top+bottom)*.5;
    const focal = distance*scale;
    for (let i = 0; i < vertices.length; i += 6) {
      vertices[i] = cx + scale*vertices[i];
      vertices[i+1] = cy - scale*vertices[i+1];
      vertices[i+2] = focal*(vertices[i+2]-1);
    }
    return {vertices, cx, cy, focal, w: (right-left)*scale, h: (top-bottom)*scale};
  }

  // INVARIANT: reciprocal depth and normal divided by depth vary linearly on screen. Interpolating
  // these quantities keeps the nearer surface visible and avoids seams on curved CAD faces.
  let depth = new Float32Array(0), normal, ambient;
  function raster(v, mesh, width, height) {
    const {indices} = mesh;
    if (depth.length < width*height) {
      ambient = new Float32Array(width*height);
      depth = new Float32Array(width*height);
      normal = new Float32Array(width*height*3);
    }
    depth.fill(-Infinity, 0, width*height);
    for (let i = 0; i < indices.length; i += 3) {
      const a = indices[i]*6, b = indices[i+1]*6, c = indices[i+2]*6;
      const x = v[a], y = v[a+1];
      const bx = v[b]-x, by = v[b+1]-y, cx = v[c]-x, cy = v[c+1]-y;
      const area = bx*cy - by*cx;
      if (area >= -1e-8) continue;
      const x0 = Math.max(0, Math.ceil(Math.min(x, v[b], v[c])-.5));
      const x1 = Math.min(width-1, Math.floor(Math.max(x, v[b], v[c])-.5));
      const y0 = Math.max(0, Math.ceil(Math.min(y, v[b+1], v[c+1])-.5));
      const y1 = Math.min(height-1, Math.floor(Math.max(y, v[b+1], v[c+1])-.5));
      const db = cy/area, dc = -by/area;
      for (let py = y0; py <= y1; py++) {
        let wb = ((x0+.5-x)*cy - (py+.5-y)*cx)/area;
        let wc = ((py+.5-y)*bx - (x0+.5-x)*by)/area;
        for (let px = x0; px <= x1; px++, wb += db, wc += dc) {
          const wa = 1 - wb - wc;
          if (wa < -1e-7 || wb < -1e-7 || wc < -1e-7) continue;
          const at = py*width+px;
          const z = wa*v[a+2]+wb*v[b+2]+wc*v[c+2];
          if (z <= depth[at]) continue;
          depth[at] = z;
          ambient[at] = mesh.ambient[i/3];
          for (let n = 0; n < 3; n++) normal[3*at+n] = wa*v[a+3+n]+wb*v[b+3+n]+wc*v[c+3+n];
        }
      }
    }
  }

  function studio() {
    const table = new Float32Array(256*256);
    const light = (x, z) => Math.exp(-x*x-z*z);
    for (let i = 0; i < table.length; i++) {
      const x = (i%256-127.5)/127.5, y = ((i>>8)-127.5)/127.5;
      const z = Math.sqrt(Math.max(0, 1-x*x-y*y));
      const rx = 2*x*z, ry = 2*y*z, rz = 2*z*z-1;
      const key = 72*light((rx+.81)/.26, (rz+.13)/.8);
      const rim = 88*light((rx-.65)/.14, (rz-.72)/.6);
      const fill = 48*light((ry-.92)/.3, (rz+.2)/.8);
      const shade = 48*light((rx-.93)/.22, (rz+.1)/.6);
      table[i] = 116 + 37*y - 23*x + 12*z + 12*ry + key + rim + fill - shade + 60*(1-z)**3;
    }
    return table;
  }

  let silver;
  function shade(frame, image, samples, moving) {
    if (!silver) silver = studio();
    const {width: w, height: h, data} = image;
    const width = w*samples, height = h*samples;
    const radius = Math.max(3, frame.h*.1);
    const radius2 = radius*radius;
    const count = moving ? 6 : 14;
    const taps = [];
    for (let t = 0; t < samples*samples; t++) {
      for (let i = 0; i < count; i++) {
        const length = 1 + radius*((i+.5)/count)**1.5;
        const angle = 2.4*i+t*Math.PI/2;
        const dx = Math.round(length*Math.cos(angle)), dy = Math.round(length*Math.sin(angle));
        taps.push(dx, dy, dx*dx+dy*dy);
      }
    }
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        let value = 0, coverage = 0;
        for (let sy = 0; sy < samples; sy++) {
          const py = y*samples + sy;
          const vy = (py+.5-frame.cy)/frame.focal;
          for (let sx = 0; sx < samples; sx++) {
            const px = x*samples + sx, at = py*width + px;
            const z = depth[at];
            if (z === -Infinity) continue;
            const vx = (frame.cx-px-.5)/frame.focal;
            const a = normal[3*at], b = normal[3*at+1], c = normal[3*at+2];
            const inv = 1 / Math.sqrt(a*a+b*b+c*c || 1);
            const nx = a*inv, ny = b*inv, nz = c*inv;
            const facing = nx*vx + ny*vy + nz;
            const d = 2*facing;
            const rx = d*nx-vx, ry = d*ny-vy, rz = d*nz-1+Math.sqrt(1+vx*vx+vy*vy);
            const scale = 127.5/Math.sqrt(rx*rx + ry*ry + rz*rz || 1);
            const u = Math.round(127.5+rx*scale), v = Math.round(127.5+ry*scale);
            let occlusion = 0;
            const first = (sy*samples+sx)*count*3;
            for (let i = first; i < first+count*3; i += 3) {
              const dx = taps[i], dy = taps[i+1];
              if (px+dx < 0 || px+dx >= width || py+dy < 0 || py+dy >= height) continue;
              const dz = depth[at+dy*width+dx] - z;
              const dot = nx*dx-ny*dy+facing*dz;
              const dist2 = taps[i+2]+dz*dz;
              if (dot > 0 && dist2 < radius2*4) {
                occlusion += Math.max(0, dot/Math.sqrt(dist2)-.035)/(1+dist2/radius2);
              }
            }
            const light = silver[u+256*v] + 15*(.5-y/h);
            value += light*Math.max(.28, 1-2.5*occlusion/count)*ambient[at];
            coverage++;
          }
        }
        if (!coverage) continue;
        const i = 4*(y*w+x);
        value /= coverage;
        data[i] = value-7;
        data[i+1] = value;
        data[i+2] = value*.96+18;
        data[i+3] = 255*coverage/(samples*samples);
      }
    }
  }

  function draw(canvas, mesh, view, moving) {
    const rect = canvas.parentElement.getBoundingClientRect();
    if (rect.width < 1 || rect.height < 1) return;
    const samples = moving ? 1 : 2;
    const density = Math.min(moving ? 1 : (window.devicePixelRatio || 1),
                             Math.sqrt((moving ? 220000 : 480000)/(rect.width*rect.height)));
    const w = Math.max(1, Math.round(rect.width*density)), h = Math.max(1, Math.round(rect.height*density));
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
    }
    const ctx = canvas.getContext('2d');
    const frame = project(mesh, view, w*samples, h*samples);
    raster(frame.vertices, mesh, w*samples, h*samples);
    const image = ctx.createImageData(w, h);
    shade(frame, image, samples, moving);
    ctx.putImageData(image, 0, 0);
    ctx.save();
    ctx.globalCompositeOperation = 'destination-over';
    ctx.translate(w*.5, h*.48 + frame.h*.49/samples);
    ctx.scale(frame.w*.58/samples, frame.h*.068/samples);
    const shadow = ctx.createRadialGradient(0, 0, 0, 0, 0, 1);
    shadow.addColorStop(0, 'rgba(24,38,61,.24)');
    shadow.addColorStop(.52, 'rgba(24,38,61,.09)');
    shadow.addColorStop(1, 'rgba(24,38,61,0)');
    ctx.fillStyle = shadow;
    ctx.fillRect(-1, -1, 2, 2);
    ctx.restore();
    canvas.parentElement.classList.add('ready');
  }

  async function mount(part) {
    const canvas = part.querySelector('canvas');
    const camera = JSON.parse(part.dataset.camera);
    const mesh = readMesh(await window.loadMesh(part.dataset.glb));
    const initial = {theta: (camera.theta+6)*radians, phi: (camera.phi-8)*radians,
                     target: camera.target, distance: camera.radius*1.25, zoom: 1};
    const view = {...initial};
    const pointers = new Map();
    let pending = false;
    function render() {
      if (pending) return;
      pending = true;
      requestAnimationFrame(() => {
        pending = false;
        canvas.style.touchAction = part.closest('.pane.full') ? 'none' : 'pan-y';
        draw(canvas, mesh, view, pointers.size > 0);
      });
    }
    function rotate(dx, dy) {
      view.theta -= dx;
      view.phi = clamp(view.phi - dy, .01, Math.PI-.01);
      render();
    }
    function zoom(factor) {
      view.zoom = clamp(view.zoom*factor, .5, 3.5);
      render();
    }
    function reset() {
      Object.assign(view, initial);
      render();
    }
    function pinch() {
      const [a, b] = pointers.values();
      return Math.max(1, Math.hypot(a.clientX-b.clientX, a.clientY-b.clientY));
    }
    canvas.style.cursor = 'grab';
    canvas.addEventListener('pointerdown', e => {
      if (e.button !== 0) return;
      canvas.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, e);
      canvas.style.cursor = 'grabbing';
    });
    canvas.addEventListener('pointermove', e => {
      const old = pointers.get(e.pointerId);
      if (!old) return;
      const before = pointers.size === 2 ? pinch() : 0;
      pointers.set(e.pointerId, e);
      if (before) zoom(pinch()/before);
      else if (pointers.size === 1) {
        const speed = Math.PI/Math.max(150, canvas.clientHeight);
        rotate((e.clientX-old.clientX)*speed, (e.clientY-old.clientY)*speed);
      }
    });
    function release(e) {
      if (pointers.delete(e.pointerId) && !pointers.size) {
        canvas.style.cursor = 'grab';
        render();
      }
    }
    for (const event of ['pointerup', 'pointercancel', 'lostpointercapture']) canvas.addEventListener(event, release);
    canvas.addEventListener('dblclick', reset);
    part.addEventListener('reset', reset);
    part.addEventListener('zoom-in', () => zoom(1.2));
    part.addEventListener('zoom-out', () => zoom(1/1.2));
    canvas.addEventListener('keydown', e => {
      if (e.altKey || e.ctrlKey || e.metaKey) return;
      const step = 10*radians;
      switch (e.key) {
        case 'ArrowLeft': rotate(-step, 0); break;
        case 'ArrowRight': rotate(step, 0); break;
        case 'ArrowUp': rotate(0, -step); break;
        case 'ArrowDown': rotate(0, step); break;
        case '+': case '=': zoom(1.2); break;
        case '-': zoom(1/1.2); break;
        case 'Home': case '0': reset(); break;
        default: return;
      }
      e.preventDefault();
    });
    new ResizeObserver(render).observe(part);
    render();
  }

  const visible = new IntersectionObserver(entries => {
    for (const entry of entries) {
      if (!entry.isIntersecting) continue;
      visible.unobserve(entry.target);
      mount(entry.target).catch(() => entry.target.classList.remove('ready'));
    }
  });
  document.querySelectorAll('.part[data-glb]').forEach(part => visible.observe(part));
})();
