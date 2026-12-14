using System.IO;
using UnityEngine;

namespace Sanguo.Presentation
{
    // Explicit production-camera renders remain valid when a hidden native window
    // has no presented backbuffer. This does not certify native window presentation.
    public static class CameraEvidenceCapture
    {
        public static Texture2D Capture(Camera camera, int width = 0, int height = 0)
        {
            bool fixedSize = width > 0 && height > 0;
            var target = new RenderTexture(fixedSize ? width : Screen.width, fixedSize ? height : Screen.height, 24);
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            Rect previousRect = camera.rect;
            float previousAspect = camera.aspect;
            Texture2D image = null;
            try
            {
                camera.targetTexture = target;
                if (fixedSize) { camera.rect = new Rect(0, 0, 1, 1); camera.aspect = width / (float)height; }
                camera.Render();
                RenderTexture.active = target;
                image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                return image;
            }
            catch
            {
                if (image != null)
                    Object.Destroy(image);
                throw;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                if (fixedSize) { camera.rect = previousRect; camera.aspect = previousAspect; }
                RenderTexture.active = previousActive;
                target.Release();
                Object.Destroy(target);
            }
        }

        public static void Save(Camera camera, string path, int width = 0, int height = 0)
        {
            Texture2D image = Capture(camera, width, height);
            try
            {
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally
            {
                Object.Destroy(image);
            }
        }
    }
}
