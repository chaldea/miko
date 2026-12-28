// The device owns a single WebGL 2 context. All renderable textures use Miko's
// top-left coordinates. Only the final blit flips the destination vertically.
let gl, rows, linear, nearest;
let nextId;
const textures = new Map();
const matrix = new Float32Array(20);
let scratch = new Uint8Array(0);

export function acquire(canvas, restored) {
    gl = canvas.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false });
    if (!gl) return false;
    canvas.addEventListener('webglcontextlost', event => event.preventDefault());
    canvas.addEventListener('webglcontextrestored', restored);
    return true;
}

export function lost() {
    return gl && gl.isContextLost();
}

function sampler(filter) {
    const value = gl.createSampler();
    gl.samplerParameteri(value, gl.TEXTURE_MIN_FILTER, filter);
    gl.samplerParameteri(value, gl.TEXTURE_MAG_FILTER, filter);
    gl.samplerParameteri(value, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.samplerParameteri(value, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return value;
}

export function setup(vertex, fragment) {
    textures.clear();
    const program = gl.createProgram();
    for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        gl.attachShader(program, shader);
        gl.deleteShader(shader);
    }
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) {
        const logs = gl.getAttachedShaders(program).map(shader => gl.getShaderInfoLog(shader));
        throw new Error([gl.getProgramInfoLog(program), ...logs].join('\n'));
    }
    gl.useProgram(program);
    gl.uniform1i(gl.getUniformLocation(program, 'maskTex'), 1);
    gl.uniform1i(gl.getUniformLocation(program, 'chroma'), 2);
    rows = gl.getUniformLocation(program, 'rows[0]');
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    // GpuVertex contains six consecutive Vector4 fields.
    for (let i = 0; i < 6; i++) {
        gl.enableVertexAttribArray(i);
        gl.vertexAttribPointer(i, 4, gl.FLOAT, false, 96, i * 16);
    }
    gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    nearest = sampler(gl.NEAREST);
    linear = sampler(gl.LINEAR);
    gl.bindSampler(1, nearest);
    gl.bindSampler(2, linear);
    // Even unused samplers must refer to a complete texture in WebGL.
    nextId = 0;
    createTexture(1, 1, false, false);
}

export function createTexture(width, height, renderable, alpha) {
    const texture = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.texStorage2D(gl.TEXTURE_2D, 1, alpha ? gl.R8 : gl.RGBA8, width, height);
    let framebuffer = null;
    if (renderable) {
        framebuffer = gl.createFramebuffer();
        gl.bindFramebuffer(gl.FRAMEBUFFER, framebuffer);
        gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
        if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) !== gl.FRAMEBUFFER_COMPLETE && !lost()) {
            gl.deleteFramebuffer(framebuffer);
            gl.deleteTexture(texture);
            throw new Error(`Incomplete WebGL framebuffer ${width}×${height}`);
        }
    }
    const id = nextId++;
    textures.set(id, { texture, framebuffer, width, height, alpha });
    return id;
}

export function deleteTexture(id) {
    const { texture, framebuffer } = textures.get(id);
    if (framebuffer) gl.deleteFramebuffer(framebuffer);
    gl.deleteTexture(texture);
    textures.delete(id);
}

// MemoryView expires on return. WebGL consumes the staging bytes synchronously.
function copy(view) {
    if (scratch.length < view.byteLength) scratch = new Uint8Array(view.byteLength);
    const bytes = scratch.subarray(0, view.byteLength);
    view.copyTo(bytes);
    return bytes;
}

export function upload(id, x, y, width, height, pixels) {
    const { texture, alpha } = textures.get(id);
    gl.bindTexture(gl.TEXTURE_2D, texture);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, x, y, width, height, alpha ? gl.RED : gl.RGBA, gl.UNSIGNED_BYTE, copy(pixels));
}

export function setColorMatrix(view) {
    view.copyTo(matrix);
    gl.uniform4fv(rows, matrix);
}

function bind(unit, id) {
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(gl.TEXTURE_2D, textures.get(id).texture);
}

export function draw(target, source, mask, chroma, replace, point, vertices) {
    const { framebuffer, width, height } = textures.get(target);
    gl.bindFramebuffer(gl.FRAMEBUFFER, framebuffer);
    gl.viewport(0, 0, width, height);
    if (replace) gl.disable(gl.BLEND);
    else gl.enable(gl.BLEND);
    bind(2, chroma);
    bind(1, mask);
    bind(0, source);
    gl.bindSampler(0, point ? nearest : linear);
    gl.bufferData(gl.ARRAY_BUFFER, copy(vertices), gl.STREAM_DRAW);
    gl.drawArrays(gl.TRIANGLES, 0, vertices.byteLength / 96);
}

// Only explicit snapshot exports require a synchronous readback.
export function readPixels(id, destination) {
    const { framebuffer, width, height } = textures.get(id);
    const pixels = new Uint8Array(destination.byteLength);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, framebuffer);
    gl.readPixels(0, 0, width, height, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
    destination.set(pixels);
}

export function present(id) {
    const { framebuffer, width, height } = textures.get(id);
    if (gl.canvas.width !== width) gl.canvas.width = width;
    if (gl.canvas.height !== height) gl.canvas.height = height;
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, framebuffer);
    gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, null);
    gl.blitFramebuffer(0, 0, width, height, 0, height, width, 0, gl.COLOR_BUFFER_BIT, gl.NEAREST);
    document.getElementById('miko-loading')?.remove();
}
