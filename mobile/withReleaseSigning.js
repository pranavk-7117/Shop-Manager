const { withAppBuildGradle } = require('expo/config-plugins');

function configureSigning(source) {
  const marker = '// Garment Manager signing';
  if (source.includes(marker)) {
    if (!source.includes('signingConfig gmInternal ? signingConfigs.debug : signingConfigs.gmProduction'))
      throw new Error('Unexpected release signing configuration');
    return source;
  }
  const release = /(\brelease\s*\{\s*)(?:\/\/[^\n]*\n\s*)*signingConfig signingConfigs\.debug/;
  if (!release.test(source) || !source.includes('    signingConfigs {'))
    throw new Error('Review the new Expo Android signing template before building');
  return source.replace(release, '$1signingConfig gmInternal ? signingConfigs.debug : signingConfigs.gmProduction')
    .replace('    signingConfigs {', `    ${marker}
    def gmInternal = project.findProperty('allowDebugReleaseSigning') == 'true'
    def gmKeys = ['KEYSTORE', 'STORE_PASSWORD', 'KEY_ALIAS', 'KEY_PASSWORD'].collect {
        System.getenv('GM_ANDROID_RELEASE_' + it)
    }
    def gmReady = gmKeys.every { it?.trim() }
    def gmCheck = project.tasks.register('verifyGarmentReleaseSigning') {
        doLast {
            if (!gmInternal && !gmReady) {
                throw new GradleException('Production signing requires all four GM_ANDROID_RELEASE_* values. See docs/ANDROID_RELEASE.md.')
            }
        }
    }
    project.tasks.matching { it.name == 'preReleaseBuild' }.configureEach {
        dependsOn gmCheck
    }
    signingConfigs {
        gmProduction {
            if (!gmInternal && gmReady) {
                storeFile project.file(gmKeys[0])
                storePassword gmKeys[1]
                keyAlias gmKeys[2]
                keyPassword gmKeys[3]
            }
        }`);
}

module.exports = config => withAppBuildGradle(config, mod => {
  if (mod.modResults.language !== 'groovy') throw new Error('Expected a Groovy app build file');
  mod.modResults.contents = configureSigning(mod.modResults.contents);
  return mod;
});
module.exports.configureSigning = configureSigning;
