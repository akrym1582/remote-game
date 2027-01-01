// Import the decoded VideoFrame directly. No JS readback of pixel planes.
export async function gpuRenderer(canvas: OffscreenCanvas, failed: () => void) {
  const adapter = await navigator.gpu?.requestAdapter();
  if (!adapter) throw Error("WebGPU unavailable");
  const device = await adapter.requestDevice();
  let disposed = false;
  const lost = () => {
    if (!disposed) failed();
  };
  void device.lost.then(lost);
  device.addEventListener("uncapturederror", lost);
  try {
    const ctx = canvas.getContext("webgpu");
    if (!ctx) throw Error("WebGPU context unavailable");
    const format = navigator.gpu.getPreferredCanvasFormat();
    ctx.configure({ device, format, alphaMode: "opaque" });
    const module = device.createShaderModule({
      code: `
      struct Vertex { @builtin(position) pos:vec4f, @location(0) uv:vec2f };
      @vertex fn vs(@builtin(vertex_index) i:u32) -> Vertex {
        let uv = vec2f(f32((i << 1u) & 2u), f32(i & 2u));
        return Vertex(vec4f(uv*vec2f(2,-2)+vec2f(-1,1),0,1),uv);
      }
      @group(0) @binding(0) var frame:texture_external;
      @group(0) @binding(1) var linear:sampler;
      @fragment fn fs(v:Vertex) -> @location(0) vec4f {
        return textureSampleBaseClampToEdge(frame,linear,v.uv);
      }`,
    });
    const pipeline = await device.createRenderPipelineAsync({
      layout: "auto",
      vertex: { module, entryPoint: "vs" },
      fragment: { module, entryPoint: "fs", targets: [{ format }] },
    });
    const sampler = device.createSampler({ magFilter: "linear", minFilter: "linear" });
    const layout = pipeline.getBindGroupLayout(0);
    let inFlight = 0;
    return {
      draw(frame: VideoFrame) {
        // A slow device should skip a decoded picture instead of accumulating
        // an unbounded queue of old frames and retained external textures.
        if (inFlight >= 2) return false;
        const external = device.importExternalTexture({ source: frame });
        const group = device.createBindGroup({
          layout,
          entries: [
            { binding: 0, resource: external },
            { binding: 1, resource: sampler },
          ],
        });
        const commands = device.createCommandEncoder();
        const pass = commands.beginRenderPass({
          colorAttachments: [
            {
              view: ctx.getCurrentTexture().createView(),
              loadOp: "clear",
              storeOp: "store",
              clearValue: [0, 0, 0, 1],
            },
          ],
        });
        pass.setPipeline(pipeline);
        pass.setBindGroup(0, group);
        pass.draw(3);
        pass.end();
        device.queue.submit([commands.finish()]);
        inFlight++;
        void device.queue.onSubmittedWorkDone().then(() => inFlight--, lost);
        return true;
      },
      close() {
        disposed = true;
        ctx.unconfigure();
        device.destroy();
      },
    };
  } catch (e) {
    disposed = true;
    device.destroy();
    throw e;
  }
}
