export function webgl(canvas: HTMLCanvasElement | OffscreenCanvas) {
  const gl = canvas.getContext("webgl2", {
    alpha: false,
    antialias: false,
  }) as WebGL2RenderingContext | null;
  if (!gl) throw Error("WebGL2 unavailable");
  const prog = gl.createProgram()!;
  function shader(type: number, source: string) {
    const sh = gl!.createShader(type)!;
    gl!.shaderSource(sh, "#version 300 es\n" + source);
    gl!.compileShader(sh);
    gl!.attachShader(prog, sh);
    gl!.deleteShader(sh);
  }
  shader(
    gl.VERTEX_SHADER,
    "out vec2 uv;void main(){vec2 p=vec2((gl_VertexID<<1)&2,gl_VertexID&2);uv=vec2(p.x,1.-p.y);gl_Position=vec4(p*2.-1.,0.,1.);}",
  );
  shader(
    gl.FRAGMENT_SHADER,
    "precision mediump float;uniform sampler2D tex;in vec2 uv;out vec4 color;void main(){color=texture(tex,uv);}",
  );
  gl.linkProgram(prog);
  if (!gl.getProgramParameter(prog, gl.LINK_STATUS)) throw Error("WebGL2 unavailable");
  gl.useProgram(prog);
  gl.bindTexture(gl.TEXTURE_2D, gl.createTexture());
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  for (const axis of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T])
    gl.texParameteri(gl.TEXTURE_2D, axis, gl.CLAMP_TO_EDGE);

  return (f: VideoFrame) => {
    if (gl.isContextLost()) throw Error("lost");
    gl.viewport(0, 0, canvas.width, canvas.height);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, f);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    if (gl.getError()) throw Error("texture");
  };
}
