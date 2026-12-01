module.exports = {
  root: true,
  extends: '@react-native',
  rules: {
    // 2026-12-01: every text box drops emoji; React Native's TextInput would let them in.
    'no-restricted-imports': ['error', { paths: [{ name: 'react-native', importNames: ['TextInput'], message: 'Use ZedTextInput from @zed/shared (it drops emoji).' }] }],
  },
};
